using System.Data;
using System.Globalization;
using System.Text.Json;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Platform.Rules.CustomFields;

public sealed record SaveCustomFieldValuesRequest(Dictionary<string, JsonElement>? Values);

public sealed record CustomFieldValueItem(long FieldId, string Code, string Label, string DataType, bool IsRequired, short? Decimals, decimal? MinValue,
    decimal? MaxValue, int? MaxLength, string? ValidationPreset, string? HelpText, string? GroupName, int DisplayOrder, bool IsSensitive,
    IReadOnlyList<CustomFieldOptionDto> Options, JsonElement? DefaultValue, object? Value, string? DisplayValue);

public sealed record CustomFieldValuesDto(string EntityType, long EntityId, bool CanEdit, IReadOnlyList<CustomFieldValueItem> Fields);

/// <summary>
/// Values of custom fields (ADR-079): one typed row per entity + field in core.CustomFieldValue (filterable and reportable, unlike a JSON blob).
/// Every read and write first asks the owning module's <see cref="ICustomFieldEntityAccess"/>, so the entity's own view / edit permissions and
/// data scope (legal entity, project) apply; the platform never reads module tables. Sensitive fields need
/// <see cref="PlatformPermissions.CustomFieldSensitiveView"/> on top and are never handed to AI tools (no AI tool reads this service).
/// Changes are audited on the owning entity (sensitive values masked).
/// </summary>
public sealed class CustomFieldValueService(IDbSession db, ICurrentUser me, IPermissionChecker permissions, IAuditLog audit,
    CustomFieldAdministration definitions, IUserDirectory users) : RepositoryBase(db)
{
    public const string SensitiveMask = "***";

    private sealed class ValueRow
    {
        public long FieldId { get; init; }
        public string? ValueText { get; init; }
        public decimal? ValueNumber { get; init; }
        public DateTime? ValueDate { get; init; }
        public bool? ValueBool { get; init; }
        public long? ValueUserId { get; init; }
        public CustomFieldRules.StoredValue ToStored() =>
            new(ValueText, ValueNumber, ValueDate is { } d ? DateOnly.FromDateTime(d) : null, ValueBool, ValueUserId);
    }

    private sealed record Applicable(CustomFieldAdministration.DefinitionRow Def, IReadOnlyList<CustomFieldAdministration.OptionRow> Options)
    {
        public CustomFieldRules.FieldSpec Spec => new(Def.FieldCode, Def.Label, Def.DataType, Def.Decimals, Def.MinValue, Def.MaxValue, Def.MaxLength,
            Def.ValidationPreset, Options.ToDictionary(o => o.OptionCode, o => o.IsActive, StringComparer.Ordinal));
    }

    public async Task<CustomFieldValuesDto> GetAsync(string entityType, long entityId, CancellationToken ct = default)
    {
        var adapter = definitions.Adapter(entityType);
        var ctx = await adapter.ResolveAsync(entityId, forEdit: false, ct);
        var fields = await ApplicableAsync(adapter, ctx);
        var values = await ValuesAsync(adapter.EntityType, entityId);
        return new CustomFieldValuesDto(adapter.EntityType, entityId, ctx.CanEdit, await ItemsAsync(fields, values));
    }

    public async Task<CustomFieldValuesDto> SaveAsync(string entityType, long entityId, SaveCustomFieldValuesRequest r, CancellationToken ct = default)
    {
        var adapter = definitions.Adapter(entityType);
        var ctx = await adapter.ResolveAsync(entityId, forEdit: true, ct);
        var input = r.Values ?? throw ValidationException.For("values", "Thiếu giá trị.");
        var sensitiveAllowed = permissions.Has(PlatformPermissions.CustomFieldSensitiveView);
        var fields = await ApplicableAsync(adapter, ctx, includeSensitive: true);
        var byCode = fields.ToDictionary(f => f.Def.FieldCode, StringComparer.OrdinalIgnoreCase);
        var current = await ValuesAsync(adapter.EntityType, entityId);

        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        var changes = new List<(Applicable Field, CustomFieldRules.StoredValue Before, CustomFieldRules.StoredValue After)>();
        foreach (var (rawCode, json) in input)
        {
            var code = rawCode.Trim().ToUpperInvariant();
            if (!byCode.TryGetValue(code, out var f))
            {
                errors[code] = ["Trường không tồn tại, đã ngừng dùng hoặc không áp dụng cho bản ghi này."];
                continue;
            }
            if (f.Def.IsSensitive && !sensitiveAllowed)
                throw new ForbiddenException($"Trường '{f.Def.Label}' là dữ liệu nhạy cảm: cần quyền {PlatformPermissions.CustomFieldSensitiveView}.");
            var before = current.GetValueOrDefault(f.Def.Id) ?? CustomFieldRules.StoredValue.Empty;
            CustomFieldRules.StoredValue after;
            try { after = CustomFieldRules.Parse(f.Spec, json, before); }
            catch (ValidationException e) { errors[f.Def.FieldCode] = [e.Message]; continue; }
            // ADR-096 (BQ-172): a field merged into the contract text is locked once the contract is signed – change it through an amendment.
            if (ctx.Signed && f.Def.LockAfterSign && after != before)
                throw new BusinessRuleException("CF_LOCKED_AFTER_SIGN",
                    $"Hợp đồng đã ký: trường '{f.Def.Label}' bị khoá sau khi ký (đã dùng trong văn bản hợp đồng). Muốn sửa phải lập phụ lục.");
            if (after.UserId is { } uid && uid != before.UserId
                && (await users.GetUsersAsync([uid], ct)).FirstOrDefault() is not { UserType: "INTERNAL", IsActive: true })
            {
                errors[f.Def.FieldCode] = [$"{f.Def.Label}: người dùng không tồn tại hoặc không còn hoạt động."];
                continue;
            }
            if (after != before) changes.Add((f, before, after));
        }

        // Required: every active, applicable field the actor can see must have a value after the change (fields hidden from the actor are not
        // theirs to fill, so they never block the save).
        foreach (var f in fields.Where(f => f.Def.IsRequired && (!f.Def.IsSensitive || sensitiveAllowed)))
        {
            var after = changes.FirstOrDefault(c => c.Field.Def.Id == f.Def.Id) is { Field: not null } c ? c.After
                : current.GetValueOrDefault(f.Def.Id) ?? CustomFieldRules.StoredValue.Empty;
            if (after.IsEmpty && !errors.ContainsKey(f.Def.FieldCode)) errors[f.Def.FieldCode] = [$"{f.Def.Label}: bắt buộc nhập."];
        }
        if (errors.Count > 0) throw new ValidationException("Giá trị trường tùy chỉnh không hợp lệ.", errors);

        if (changes.Count > 0)
            await Db.InTransactionAsync(async () =>
            {
                foreach (var (f, _, after) in changes)
                {
                    if (after.IsEmpty)
                    {
                        await ExecAsync("DELETE FROM core.CustomFieldValue WHERE FieldId = @FieldId AND EntityId = @entityId;", new { FieldId = f.Def.Id, entityId });
                        continue;
                    }
                    var args = new
                    {
                        me.TenantId, EntityType = adapter.EntityType, entityId, FieldId = f.Def.Id, after.Text, after.Number,
                        Date = after.Date?.ToDateTime(TimeOnly.MinValue), after.Bool, ValUser = after.UserId, Actor = me.UserId,
                    };
                    var n = await ExecAsync("""
                        UPDATE core.CustomFieldValue SET ValueText = @Text, ValueNumber = @Number, ValueDate = @Date, ValueBool = @Bool, ValueUserId = @ValUser,
                            UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @Actor
                        WHERE FieldId = @FieldId AND EntityId = @entityId;
                        """, args);
                    if (n == 0)
                        await ExecAsync("""
                            INSERT core.CustomFieldValue (TenantId, EntityType, EntityId, FieldId, ValueText, ValueNumber, ValueDate, ValueBool, ValueUserId, CreatedBy)
                            VALUES (@TenantId, @EntityType, @entityId, @FieldId, @Text, @Number, @Date, @Bool, @ValUser, @Actor);
                            """, args);
                }
                string? Shown(Applicable f, CustomFieldRules.StoredValue v) =>
                    v.IsEmpty ? null : f.Def.IsSensitive ? SensitiveMask : CustomFieldRules.Display(f.Def.DataType, v);
                await audit.WriteAsync("CUSTOM_FIELDS_UPDATE", ctx.AuditEntityName, entityId,
                    changes.ToDictionary(c => "cf." + c.Field.Def.FieldCode, c => Shown(c.Field, c.Before)),
                    changes.ToDictionary(c => "cf." + c.Field.Def.FieldCode, c => Shown(c.Field, c.After)), ctx.LegalEntityId, ct);
            }, IsolationLevel.ReadCommitted, ct);

        return await GetAsync(adapter.EntityType, entityId, ct);
    }

    // ------------------------------------------------------------------------------------------------------------------ helpers

    /// <summary>Active definitions of the type that apply to the record (scope by project / property type), sensitive ones only when allowed.</summary>
    private async Task<IReadOnlyList<Applicable>> ApplicableAsync(ICustomFieldEntityAccess adapter, CustomFieldEntityContext ctx, bool includeSensitive = false)
    {
        var sensitive = includeSensitive || permissions.Has(PlatformPermissions.CustomFieldSensitiveView);
        var defs = (await QueryAsync<CustomFieldAdministration.DefinitionRow>($"""
            SELECT {CustomFieldAdministration.DefinitionColumns} FROM core.CustomFieldDefinition
            WHERE EntityType = @type AND IsDeleted = 0 AND IsActive = 1 AND (@sensitive = 1 OR IsSensitive = 0)
            ORDER BY DisplayOrder, Id;
            """, new { type = adapter.EntityType, sensitive })).ToList();
        defs = defs.Where(d =>
            (d.ScopeProjects.Count == 0 || ctx.ProjectId is { } p && d.ScopeProjects.Contains(p))
            && (d.ScopePropertyTypes.Count == 0 || ctx.PropertyTypeId is { } t && d.ScopePropertyTypes.Contains(t))).ToList();
        if (defs.Count == 0) return [];
        var options = (await QueryAsync<CustomFieldAdministration.OptionRow>("""
            SELECT Id, FieldId, OptionCode, Label, DisplayOrder, IsActive FROM core.CustomFieldOption WHERE FieldId IN @ids ORDER BY DisplayOrder, Id;
            """, new { ids = defs.Select(d => d.Id).ToArray() })).ToLookup(o => o.FieldId);
        return defs.Select(d => new Applicable(d, options[d.Id].ToList())).ToList();
    }

    private async Task<Dictionary<long, CustomFieldRules.StoredValue>> ValuesAsync(string entityType, long entityId) =>
        (await QueryAsync<ValueRow>("""
            SELECT FieldId, ValueText, ValueNumber, ValueDate, ValueBool, ValueUserId FROM core.CustomFieldValue
            WHERE EntityType = @entityType AND EntityId = @entityId;
            """, new { entityType, entityId })).ToDictionary(v => v.FieldId, v => v.ToStored());

    private async Task<IReadOnlyList<CustomFieldValueItem>> ItemsAsync(IReadOnlyList<Applicable> fields, Dictionary<long, CustomFieldRules.StoredValue> values)
    {
        var userIds = values.Values.Where(v => v.UserId is not null).Select(v => v.UserId!.Value).Distinct().ToList();
        var names = userIds.Count == 0 ? new Dictionary<long, string>()
            : (await users.GetUsersAsync(userIds)).ToDictionary(u => u.Id, u => u.FullName);
        return fields.Select(f =>
        {
            var v = values.GetValueOrDefault(f.Def.Id) ?? CustomFieldRules.StoredValue.Empty;
            var labels = f.Options.ToDictionary(o => o.OptionCode, o => o.Label, StringComparer.Ordinal);
            string? display = f.Def.DataType switch
            {
                _ when v.IsEmpty => null,
                CustomFieldTypes.Select => labels.GetValueOrDefault(v.Text!, v.Text!),
                CustomFieldTypes.MultiSelect => string.Join(", ", CustomFieldRules.ReadCodes(v.Text!).Select(c => labels.GetValueOrDefault(c, c))),
                CustomFieldTypes.User => names.GetValueOrDefault(v.UserId!.Value, $"#{v.UserId}"),
                CustomFieldTypes.Boolean => v.Bool == true ? "Có" : "Không",
                CustomFieldTypes.Date => v.Date!.Value.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
                _ => CustomFieldRules.Display(f.Def.DataType, v),
            };
            return new CustomFieldValueItem(f.Def.Id, f.Def.FieldCode, f.Def.Label, f.Def.DataType, f.Def.IsRequired, f.Def.Decimals, f.Def.MinValue,
                f.Def.MaxValue, f.Def.MaxLength, f.Def.ValidationPreset, f.Def.HelpText, f.Def.GroupName, f.Def.DisplayOrder, f.Def.IsSensitive,
                f.Options.Select(o => new CustomFieldOptionDto(o.OptionCode, o.Label, o.DisplayOrder, o.IsActive, 0)).ToList(),
                f.Def.DefaultValueJson is null ? null : JsonDocument.Parse(f.Def.DefaultValueJson).RootElement.Clone(),
                CustomFieldRules.ToApi(f.Def.DataType, v), display);
        }).ToList();
    }
}
