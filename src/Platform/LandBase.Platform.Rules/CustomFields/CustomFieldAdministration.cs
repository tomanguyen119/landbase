using System.Data;
using System.Text.Json;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Platform.Rules.CustomFields;

public sealed record CustomFieldOptionInput(string? Code, string? Label, bool? IsActive);

public sealed record CustomFieldDefinitionRequest(string? EntityType, string? FieldCode, string? Label, string? DataType, bool? IsRequired,
    short? Decimals, decimal? MinValue, decimal? MaxValue, int? MaxLength, string? ValidationPreset, JsonElement? DefaultValue, string? HelpText,
    string? GroupName, int? DisplayOrder, IReadOnlyList<long>? ScopeProjectIds, IReadOnlyList<long>? ScopePropertyTypeIds, bool? IsSensitive,
    bool? IsActive, IReadOnlyList<CustomFieldOptionInput>? Options, string? RowVersion, string? DataClassification = null,
    string? ProcessingPurpose = null, bool? LockAfterSign = null);

public sealed record CustomFieldReorderRequest(string? EntityType, IReadOnlyList<long>? FieldIds);

public sealed record CustomFieldOptionDto(string Code, string Label, int DisplayOrder, bool IsActive, int UsageCount);

public sealed record CustomFieldDefinitionDto(long Id, string EntityType, string FieldCode, string Label, string DataType, bool IsRequired,
    short? Decimals, decimal? MinValue, decimal? MaxValue, int? MaxLength, string? ValidationPreset, JsonElement? DefaultValue, string? HelpText,
    string? GroupName, int DisplayOrder, IReadOnlyList<long> ScopeProjectIds, IReadOnlyList<long> ScopePropertyTypeIds, bool IsSensitive,
    bool IsActive, int ValueCount, IReadOnlyList<CustomFieldOptionDto> Options, string RowVersion, string DataClassification = "THONG_THUONG",
    string? ProcessingPurpose = null, bool LockAfterSign = true);

public sealed record CustomFieldEntityTypeDto(string EntityType, string Label, IReadOnlyCollection<string> SupportedScopes);

/// <summary>
/// Custom field definitions per tenant and entity type (ADR-079). The code is immutable and never reused (unique without filter, no delete);
/// a field is deactivated, never deleted. The data type cannot change once values exist (also a trigger, V143). Options keep their code; an
/// option in use is deactivated, an unused one may be removed. Fields that would hold identity numbers or bank accounts are refused: personal
/// data belongs to CRM's encrypted fields.
/// </summary>
public sealed class CustomFieldAdministration(IDbSession db, ICurrentUser me, IPermissionChecker permissions, IAuditLog audit,
    IEnumerable<ICustomFieldEntityAccess> entityTypes, IUserDirectory users) : RepositoryBase(db)
{
    public const string AuditEntity = "core.CustomFieldDefinition";

    internal sealed class DefinitionRow
    {
        public long Id { get; init; }
        public string EntityType { get; init; } = "";
        public string FieldCode { get; init; } = "";
        public string Label { get; init; } = "";
        public string DataType { get; init; } = "";
        public bool IsRequired { get; init; }
        public short? Decimals { get; init; }
        public decimal? MinValue { get; init; }
        public decimal? MaxValue { get; init; }
        public int? MaxLength { get; init; }
        public string? ValidationPreset { get; init; }
        public string? DefaultValueJson { get; init; }
        public string? HelpText { get; init; }
        public string? GroupName { get; init; }
        public int DisplayOrder { get; init; }
        public string? ScopeProjectIdsJson { get; init; }
        public string? ScopePropertyTypeIdsJson { get; init; }
        public bool IsSensitive { get; init; }
        public bool IsActive { get; init; }
        public byte[] RowVersion { get; init; } = [];
        public string DataClassification { get; init; } = CustomFieldClassifications.Normal;
        public string? ProcessingPurpose { get; init; }
        public bool LockAfterSign { get; init; } = true;

        public IReadOnlyList<long> ScopeProjects => Ids(ScopeProjectIdsJson);
        public IReadOnlyList<long> ScopePropertyTypes => Ids(ScopePropertyTypeIdsJson);

        private static IReadOnlyList<long> Ids(string? json) => json is null ? [] : JsonSerializer.Deserialize<List<long>>(json) ?? [];
    }

    internal sealed record OptionRow(long Id, long FieldId, string OptionCode, string Label, int DisplayOrder, bool IsActive);

    internal const string DefinitionColumns = """
        Id, EntityType, FieldCode, Label, DataType, IsRequired, Decimals, MinValue, MaxValue, MaxLength, ValidationPreset, DefaultValueJson, HelpText,
        GroupName, DisplayOrder, ScopeProjectIdsJson, ScopePropertyTypeIdsJson, IsSensitive, IsActive, RowVersion, DataClassification, ProcessingPurpose,
        LockAfterSign
        """;

    public IReadOnlyList<CustomFieldEntityTypeDto> EntityTypes() =>
        entityTypes.OrderBy(e => e.EntityType, StringComparer.Ordinal).Select(e => new CustomFieldEntityTypeDto(e.EntityType, e.Label, e.SupportedScopes)).ToList();

    internal ICustomFieldEntityAccess Adapter(string? entityType)
    {
        var code = (entityType ?? "").Trim().ToUpperInvariant();
        return entityTypes.FirstOrDefault(e => e.EntityType == code)
               ?? throw ValidationException.For("entityType", "Loại đối tượng không hỗ trợ trường tùy chỉnh.");
    }

    /// <summary>
    /// Definitions of an entity type. Managers see every field (inactive ones with <paramref name="includeInactive"/>); a user who may view the
    /// entity type sees the active fields (for list filters), sensitive ones only with the sensitive-view permission.
    /// </summary>
    public async Task<IReadOnlyList<CustomFieldDefinitionDto>> ListAsync(string? entityType, bool includeInactive, CancellationToken ct = default)
    {
        var adapter = Adapter(entityType);
        var manager = permissions.Has(PlatformPermissions.CustomFieldManage);
        if (!manager) permissions.Ensure(adapter.ViewPermission);
        var sensitive = manager || permissions.Has(PlatformPermissions.CustomFieldSensitiveView);
        var rows = (await QueryAsync<DefinitionRow>($"""
            SELECT {DefinitionColumns} FROM core.CustomFieldDefinition
            WHERE EntityType = @type AND IsDeleted = 0 AND (@inactive = 1 OR IsActive = 1) AND (@sensitive = 1 OR IsSensitive = 0)
            ORDER BY DisplayOrder, Id;
            """, new { type = adapter.EntityType, inactive = manager && includeInactive, sensitive })).ToList();
        return await ToDtosAsync(rows, manager);
    }

    public async Task<CustomFieldDefinitionDto> GetAsync(long id, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.CustomFieldManage);
        return (await ToDtosAsync([await LoadAsync(id)], true))[0];
    }

    public async Task<CustomFieldDefinitionDto> CreateAsync(CustomFieldDefinitionRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.CustomFieldManage);
        var adapter = Adapter(r.EntityType);
        var code = CustomFieldRules.NormalizeCode(r.FieldCode, "fieldCode");
        var type = (r.DataType ?? "").Trim().ToUpperInvariant();
        if (!CustomFieldTypes.All.Contains(type)) throw ValidationException.For("dataType", "Kiểu dữ liệu không hợp lệ.");
        var v = await ValidateAsync(adapter, code, type, r, existingOptions: [], usedCodes: new HashSet<string>(), null, ct);
        return await Db.InTransactionAsync(async () =>
        {
            if (await ScalarAsync<int>("""
                    SELECT COUNT(*) FROM core.CustomFieldDefinition WITH (UPDLOCK, HOLDLOCK) WHERE EntityType = @type AND FieldCode = @code;
                    """, new { type = adapter.EntityType, code }) > 0)
                throw new ConflictException($"Mã trường '{code}' đã được dùng cho loại đối tượng này (mã không dùng lại).", "CF_CODE_EXISTS");
            var order = r.DisplayOrder ?? (await ScalarAsync<int?>("SELECT MAX(DisplayOrder) FROM core.CustomFieldDefinition WHERE EntityType = @type;",
                new { type = adapter.EntityType }) ?? 0) + 10;
            var id = await ScalarAsync<long>("""
                INSERT core.CustomFieldDefinition (TenantId, EntityType, FieldCode, Label, DataType, IsRequired, Decimals, MinValue, MaxValue, MaxLength,
                    ValidationPreset, DefaultValueJson, HelpText, GroupName, DisplayOrder, ScopeProjectIdsJson, ScopePropertyTypeIdsJson, IsSensitive,
                    IsActive, DataClassification, ProcessingPurpose, LockAfterSign, CreatedBy)
                OUTPUT inserted.Id
                VALUES (@TenantId, @EntityType, @FieldCode, @Label, @DataType, @IsRequired, @Decimals, @MinValue, @MaxValue, @MaxLength, @ValidationPreset,
                    @DefaultValueJson, @HelpText, @GroupName, @DisplayOrder, @ScopeProjectIdsJson, @ScopePropertyTypeIdsJson, @IsSensitive, @IsActive,
                    @DataClassification, @ProcessingPurpose, @LockAfterSign, @UserId);
                """, new
            {
                me.TenantId, EntityType = adapter.EntityType, FieldCode = code, v.Label, DataType = type, v.IsRequired, v.Decimals, v.MinValue, v.MaxValue,
                v.MaxLength, v.ValidationPreset, v.DefaultValueJson, v.HelpText, v.GroupName, DisplayOrder = order, v.ScopeProjectIdsJson,
                v.ScopePropertyTypeIdsJson, v.IsSensitive, IsActive = r.IsActive ?? true, v.DataClassification, v.ProcessingPurpose, v.LockAfterSign, me.UserId,
            });
            await SaveOptionsAsync(id, v.Options, [], new HashSet<string>());
            await audit.WriteAsync("CREATE", AuditEntity, id, null, new { EntityType = adapter.EntityType, FieldCode = code, DataType = type, v.Label,
                v.IsRequired, v.IsSensitive, v.DataClassification, v.ProcessingPurpose, v.LockAfterSign, Options = v.Options.Select(o => o.Code) }, ct: ct);
            return (await ToDtosAsync([await LoadAsync(id)], true))[0];
        }, IsolationLevel.ReadCommitted, ct);
    }

    public async Task<CustomFieldDefinitionDto> UpdateAsync(long id, CustomFieldDefinitionRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.CustomFieldManage);
        var rowVersion = RowVersion(r.RowVersion);
        var before = await LoadAsync(id);
        var adapter = Adapter(before.EntityType);
        if (r.EntityType is { Length: > 0 } et && !string.Equals(et.Trim(), before.EntityType, StringComparison.OrdinalIgnoreCase))
            throw new BusinessRuleException("CF_CODE_IMMUTABLE", "Không đổi loại đối tượng của trường.");
        if (r.FieldCode is { Length: > 0 } fc && !string.Equals(fc.Trim(), before.FieldCode, StringComparison.OrdinalIgnoreCase))
            throw new BusinessRuleException("CF_CODE_IMMUTABLE", "Mã trường là bất biến; tạo trường mới nếu cần mã khác.");
        var type = (r.DataType ?? before.DataType).Trim().ToUpperInvariant();
        if (!CustomFieldTypes.All.Contains(type)) throw ValidationException.For("dataType", "Kiểu dữ liệu không hợp lệ.");
        var valueCount = await ScalarAsync<int>("SELECT COUNT(*) FROM core.CustomFieldValue WHERE FieldId = @id;", new { id });
        if (type != before.DataType && valueCount > 0)
            throw new BusinessRuleException("CF_TYPE_LOCKED", $"Trường đã có {valueCount} giá trị: không đổi kiểu dữ liệu (tạo trường mới nếu cần).");
        var existing = (await QueryAsync<OptionRow>("SELECT Id, FieldId, OptionCode, Label, DisplayOrder, IsActive FROM core.CustomFieldOption WHERE FieldId = @id;",
            new { id })).ToList();
        var used = await UsedOptionCodesAsync(id, before.DataType);
        var v = await ValidateAsync(adapter, before.FieldCode, type, r, existing, used, before, ct);
        return await Db.InTransactionAsync(async () =>
        {
            var n = await ExecAsync("""
                UPDATE core.CustomFieldDefinition SET Label = @Label, DataType = @DataType, IsRequired = @IsRequired, Decimals = @Decimals,
                    MinValue = @MinValue, MaxValue = @MaxValue, MaxLength = @MaxLength, ValidationPreset = @ValidationPreset,
                    DefaultValueJson = @DefaultValueJson, HelpText = @HelpText, GroupName = @GroupName, DisplayOrder = @DisplayOrder,
                    ScopeProjectIdsJson = @ScopeProjectIdsJson, ScopePropertyTypeIdsJson = @ScopePropertyTypeIdsJson, IsSensitive = @IsSensitive,
                    IsActive = @IsActive, DataClassification = @DataClassification, ProcessingPurpose = @ProcessingPurpose, LockAfterSign = @LockAfterSign,
                    UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                WHERE Id = @id AND IsDeleted = 0 AND RowVersion = @rowVersion;
                """, new
            {
                v.Label, DataType = type, v.IsRequired, v.Decimals, v.MinValue, v.MaxValue, v.MaxLength, v.ValidationPreset, v.DefaultValueJson,
                v.HelpText, v.GroupName, DisplayOrder = r.DisplayOrder ?? before.DisplayOrder, v.ScopeProjectIdsJson, v.ScopePropertyTypeIdsJson,
                v.IsSensitive, IsActive = r.IsActive ?? before.IsActive, v.DataClassification, v.ProcessingPurpose, v.LockAfterSign, me.UserId, id, rowVersion,
            });
            if (n == 0) throw new ConcurrencyConflictException();
            await SaveOptionsAsync(id, v.Options, existing, used);
            await audit.WriteAsync("UPDATE", AuditEntity, id,
                new { before.Label, before.DataType, before.IsRequired, before.IsSensitive, before.IsActive, before.DataClassification, before.ProcessingPurpose,
                    before.LockAfterSign, Options = existing.Select(o => $"{o.OptionCode}:{o.IsActive}") },
                new { v.Label, DataType = type, v.IsRequired, v.IsSensitive, IsActive = r.IsActive ?? before.IsActive, v.DataClassification, v.ProcessingPurpose,
                    v.LockAfterSign, Options = v.Options.Select(o => $"{o.Code}:{o.IsActive}") }, ct: ct);
            return (await ToDtosAsync([await LoadAsync(id)], true))[0];
        }, IsolationLevel.ReadCommitted, ct);
    }

    /// <summary>Sets the display order of the given fields (drag and drop on the administration screen).</summary>
    public async Task<IReadOnlyList<CustomFieldDefinitionDto>> ReorderAsync(CustomFieldReorderRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.CustomFieldManage);
        var adapter = Adapter(r.EntityType);
        var ids = r.FieldIds ?? throw ValidationException.For("fieldIds", "Thiếu danh sách trường.");
        if (ids.Distinct().Count() != ids.Count) throw ValidationException.For("fieldIds", "Danh sách trường bị trùng.");
        await Db.InTransactionAsync(async () =>
        {
            var known = (await QueryAsync<long>("SELECT Id FROM core.CustomFieldDefinition WHERE EntityType = @type AND IsDeleted = 0 AND Id IN @ids;",
                new { type = adapter.EntityType, ids = ids.DefaultIfEmpty(0).ToArray() })).ToHashSet();
            if (ids.Any(i => !known.Contains(i))) throw ValidationException.For("fieldIds", "Có trường không thuộc loại đối tượng này.");
            for (var i = 0; i < ids.Count; i++)
                await ExecAsync("UPDATE core.CustomFieldDefinition SET DisplayOrder = @order, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId WHERE Id = @id;",
                    new { order = (i + 1) * 10, id = ids[i], me.UserId });
            await audit.WriteAsync("REORDER", AuditEntity, null, null, new { EntityType = adapter.EntityType, FieldIds = ids }, ct: ct);
        }, IsolationLevel.ReadCommitted, ct);
        return await ListAsync(adapter.EntityType, includeInactive: true, ct);
    }

    // ------------------------------------------------------------------------------------------------------------------ helpers

    private sealed record Validated(string Label, bool IsRequired, short? Decimals, decimal? MinValue, decimal? MaxValue, int? MaxLength,
        string? ValidationPreset, string? DefaultValueJson, string? HelpText, string? GroupName, string? ScopeProjectIdsJson,
        string? ScopePropertyTypeIdsJson, bool IsSensitive, IReadOnlyList<(string Code, string Label, bool IsActive)> Options, string DataClassification,
        string? ProcessingPurpose, bool LockAfterSign);

    private async Task<Validated> ValidateAsync(ICustomFieldEntityAccess adapter, string code, string type, CustomFieldDefinitionRequest r,
        IReadOnlyList<OptionRow> existingOptions, IReadOnlySet<string> usedCodes, DefinitionRow? before, CancellationToken ct)
    {
        var label = (r.Label ?? "").Trim();
        if (label.Length is 0 or > 200) throw ValidationException.For("label", "Tên hiển thị bắt buộc, tối đa 200 ký tự.");
        if (CustomFieldRules.LooksLikeRestrictedPii(code, label))
            throw new BusinessRuleException("CF_PII_NOT_ALLOWED",
                "Không khai báo số giấy tờ tùy thân, mã số thuế cá nhân, số BHXH / BHYT, giấy phép lái xe, tài khoản ngân hàng, số thẻ… hay dữ liệu nhạy " +
                "cảm (sức khoẻ, tôn giáo, chính kiến, tiền án, sinh trắc học, xu hướng tình dục, vị trí cá nhân) thành trường tùy chỉnh: dữ liệu cá nhân " +
                "định danh phải lưu ở trường mã hóa của CRM (Luật Bảo vệ dữ liệu cá nhân 91/2025/QH15, Nghị định 356/2025/NĐ-CP).");
        var s = CustomFieldRules.ValidateSettings(type, r.Decimals, r.MinValue, r.MaxValue, r.MaxLength, r.ValidationPreset);
        string? Opt(string? text, int max, string field)
        {
            var t = text?.Trim();
            if (string.IsNullOrEmpty(t)) return null;
            return t.Length <= max ? t : throw ValidationException.For(field, $"Tối đa {max} ký tự.");
        }
        var help = Opt(r.HelpText, 500, "helpText");
        var group = Opt(r.GroupName, 100, "groupName");

        string? ScopeJson(IReadOnlyList<long>? ids, string scope, string field)
        {
            if (ids is null || ids.Count == 0) return null;
            if (!adapter.SupportedScopes.Contains(scope)) throw ValidationException.For(field, "Loại đối tượng này không giới hạn theo phạm vi đó.");
            if (ids.Any(i => i <= 0) || ids.Count > 200) throw ValidationException.For(field, "Danh sách phạm vi không hợp lệ.");
            return JsonSerializer.Serialize(ids.Distinct().OrderBy(i => i));
        }
        var scopeProjects = ScopeJson(r.ScopeProjectIds, CustomFieldScopes.Project, "scopeProjectIds");
        var scopeTypes = ScopeJson(r.ScopePropertyTypeIds, CustomFieldScopes.PropertyType, "scopePropertyTypeIds");

        // Options: order = display order; codes immutable; a used option cannot disappear (deactivate it instead).
        var options = new List<(string Code, string Label, bool IsActive)>();
        if (CustomFieldTypes.HasOptions(type))
        {
            var input = r.Options ?? [];
            if (input.Count == 0) throw ValidationException.For("options", "Trường lựa chọn cần ít nhất một lựa chọn.");
            if (input.Count > CustomFieldRules.MaxOptions) throw ValidationException.For("options", $"Tối đa {CustomFieldRules.MaxOptions} lựa chọn.");
            foreach (var o in input)
            {
                var oc = CustomFieldRules.NormalizeCode(o.Code, "options");
                var ol = (o.Label ?? "").Trim();
                if (ol.Length is 0 or > 200) throw ValidationException.For("options", $"Lựa chọn {oc}: nhãn bắt buộc, tối đa 200 ký tự.");
                if (options.Any(x => x.Code == oc)) throw ValidationException.For("options", $"Mã lựa chọn {oc} bị trùng.");
                options.Add((oc, ol, o.IsActive ?? true));
            }
            var removedInUse = existingOptions.Where(e => options.All(o => o.Code != e.OptionCode) && usedCodes.Contains(e.OptionCode)).Select(e => e.OptionCode).ToList();
            if (removedInUse.Count > 0)
                throw new BusinessRuleException("CF_OPTION_IN_USE", $"Lựa chọn đang được dùng, chỉ ngừng dùng được (không xóa): {string.Join(", ", removedInUse)}.");
            if (options.All(o => !o.IsActive)) throw ValidationException.For("options", "Cần ít nhất một lựa chọn đang dùng.");
        }
        else if (r.Options is { Count: > 0 }) throw ValidationException.For("options", "Chỉ trường lựa chọn mới có danh sách lựa chọn.");

        string? defaultJson = null;
        if (r.DefaultValue is { ValueKind: not (JsonValueKind.Null or JsonValueKind.Undefined) } dv)
        {
            var spec = new CustomFieldRules.FieldSpec(code, label, type, s.Decimals, s.Min, s.Max, s.MaxLength, s.Preset,
                options.ToDictionary(o => o.Code, o => o.IsActive));
            var parsed = CustomFieldRules.Parse(spec, dv);
            if (!parsed.IsEmpty)
            {
                if (parsed.UserId is { } uid && (await users.GetUsersAsync([uid], ct)).FirstOrDefault() is not { UserType: "INTERNAL", IsActive: true })
                    throw ValidationException.For("defaultValue", "Người dùng mặc định không hợp lệ.");
                defaultJson = JsonSerializer.Serialize(CustomFieldRules.ToApi(type, parsed));
                if (defaultJson.Length > 1000) throw ValidationException.For("defaultValue", "Giá trị mặc định quá dài.");
            }
        }
        // ADR-096 (BQ-172): the data classification is declared (THONG_THUONG / NHAY_CAM); "nhạy cảm" is the same flag as isSensitive (masked,
        // special permission). A request may give either; both must agree. An update that gives neither keeps the stored one.
        var classification = r.DataClassification?.Trim().ToUpperInvariant() is { Length: > 0 } dc
            ? (CustomFieldClassifications.All.Contains(dc) ? dc : throw ValidationException.For("dataClassification", "Phân loại dữ liệu là THONG_THUONG hoặc NHAY_CAM."))
            : r.IsSensitive is { } flag ? CustomFieldClassifications.Of(flag)
            : before?.DataClassification ?? CustomFieldClassifications.Normal;
        if (r.IsSensitive is { } given && CustomFieldClassifications.Of(given) != classification)
            throw ValidationException.For("dataClassification", "Phân loại dữ liệu không khớp với cờ nhạy cảm.");
        var sensitive = classification == CustomFieldClassifications.Sensitive;
        if (sensitive && type == CustomFieldTypes.User) throw ValidationException.For("isSensitive", "Trường người dùng không đánh dấu nhạy cảm.");
        // The processing purpose is mandatory for every new field (a field created before ADR-096 may keep none until it is edited with one).
        var purpose = r.ProcessingPurpose is null ? before?.ProcessingPurpose : Opt(r.ProcessingPurpose, 500, "processingPurpose");
        if (purpose is null && (before is null || r.ProcessingPurpose is not null))
            throw ValidationException.For("processingPurpose", "Khai báo mục đích xử lý của dữ liệu trường này (tối đa 500 ký tự).");
        // Contract fields: locked after signing unless declared "theo dõi nội bộ" (lockAfterSign = false). Default yes.
        var lockAfterSign = r.LockAfterSign ?? before?.LockAfterSign ?? true;
        return new Validated(label, r.IsRequired ?? false, s.Decimals, s.Min, s.Max, s.MaxLength, s.Preset, defaultJson, help, group, scopeProjects,
            scopeTypes, sensitive, options, classification, purpose, lockAfterSign);
    }

    private async Task SaveOptionsAsync(long fieldId, IReadOnlyList<(string Code, string Label, bool IsActive)> options, IReadOnlyList<OptionRow> existing,
        IReadOnlySet<string> used)
    {
        foreach (var gone in existing.Where(e => options.All(o => o.Code != e.OptionCode)))
        {
            if (used.Contains(gone.OptionCode)) throw new BusinessRuleException("CF_OPTION_IN_USE", $"Lựa chọn {gone.OptionCode} đang được dùng.");
            await ExecAsync("DELETE FROM core.CustomFieldOption WHERE Id = @Id;", new { gone.Id });
        }
        for (var i = 0; i < options.Count; i++)
        {
            var o = options[i];
            var current = existing.FirstOrDefault(e => e.OptionCode == o.Code);
            if (current is null)
                await ExecAsync("""
                    INSERT core.CustomFieldOption (TenantId, FieldId, OptionCode, Label, DisplayOrder, IsActive, CreatedBy)
                    VALUES (@TenantId, @fieldId, @Code, @Label, @order, @IsActive, @UserId);
                    """, new { me.TenantId, fieldId, o.Code, o.Label, order = (i + 1) * 10, o.IsActive, me.UserId });
            else
                await ExecAsync("""
                    UPDATE core.CustomFieldOption SET Label = @Label, DisplayOrder = @order, IsActive = @IsActive, UpdatedAt = SYSUTCDATETIME(),
                        UpdatedBy = @UserId WHERE Id = @Id;
                    """, new { o.Label, order = (i + 1) * 10, o.IsActive, me.UserId, current.Id });
        }
    }

    /// <summary>Option codes held by at least one value of the field.</summary>
    private async Task<IReadOnlySet<string>> UsedOptionCodesAsync(long fieldId, string type)
    {
        if (!CustomFieldTypes.HasOptions(type)) return new HashSet<string>();
        var sql = type == CustomFieldTypes.Select
            ? "SELECT DISTINCT ValueText FROM core.CustomFieldValue WHERE FieldId = @fieldId AND ValueText IS NOT NULL;"
            : $"SELECT DISTINCT j.[value] FROM core.CustomFieldValue v CROSS APPLY {SqlCompat.OpenJson("v.ValueText")} j WHERE v.FieldId = @fieldId AND v.ValueText IS NOT NULL;";
        return (await QueryAsync<string>(sql, new { fieldId })).ToHashSet(StringComparer.Ordinal);
    }

    internal async Task<DefinitionRow> LoadAsync(long id) =>
        await FirstAsync<DefinitionRow>($"SELECT {DefinitionColumns} FROM core.CustomFieldDefinition WHERE Id = @id AND IsDeleted = 0;", new { id })
        ?? throw new NotFoundException("Trường tùy chỉnh", id);

    private async Task<IReadOnlyList<CustomFieldDefinitionDto>> ToDtosAsync(IReadOnlyList<DefinitionRow> rows, bool withUsage)
    {
        if (rows.Count == 0) return [];
        var ids = rows.Select(r => r.Id).ToArray();
        var options = (await QueryAsync<OptionRow>("""
            SELECT Id, FieldId, OptionCode, Label, DisplayOrder, IsActive FROM core.CustomFieldOption WHERE FieldId IN @ids ORDER BY DisplayOrder, Id;
            """, new { ids })).ToLookup(o => o.FieldId);
        var counts = withUsage
            ? (await QueryAsync<(long FieldId, int N)>("SELECT FieldId, COUNT(*) FROM core.CustomFieldValue WHERE FieldId IN @ids GROUP BY FieldId;", new { ids }))
                .ToDictionary(x => x.FieldId, x => x.N)
            : [];
        var result = new List<CustomFieldDefinitionDto>();
        foreach (var r in rows)
        {
            var used = withUsage ? await OptionUsageAsync(r) : new Dictionary<string, int>();
            result.Add(new CustomFieldDefinitionDto(r.Id, r.EntityType, r.FieldCode, r.Label, r.DataType, r.IsRequired, r.Decimals, r.MinValue, r.MaxValue,
                r.MaxLength, r.ValidationPreset, r.DefaultValueJson is null ? null : JsonDocument.Parse(r.DefaultValueJson).RootElement.Clone(), r.HelpText,
                r.GroupName, r.DisplayOrder, r.ScopeProjects, r.ScopePropertyTypes, r.IsSensitive, r.IsActive, counts.GetValueOrDefault(r.Id),
                options[r.Id].Select(o => new CustomFieldOptionDto(o.OptionCode, o.Label, o.DisplayOrder, o.IsActive, used.GetValueOrDefault(o.OptionCode))).ToList(),
                Convert.ToBase64String(r.RowVersion), r.DataClassification, r.ProcessingPurpose, r.LockAfterSign));
        }
        return result;
    }

    private async Task<Dictionary<string, int>> OptionUsageAsync(DefinitionRow r)
    {
        if (!CustomFieldTypes.HasOptions(r.DataType)) return [];
        var sql = r.DataType == CustomFieldTypes.Select
            ? "SELECT ValueText AS Code, COUNT(*) AS N FROM core.CustomFieldValue WHERE FieldId = @Id AND ValueText IS NOT NULL GROUP BY ValueText;"
            : $"SELECT j.[value] AS Code, COUNT(*) AS N FROM core.CustomFieldValue v CROSS APPLY {SqlCompat.OpenJson("v.ValueText")} j WHERE v.FieldId = @Id GROUP BY j.[value];";
        return (await QueryAsync<(string Code, int N)>(sql, new { r.Id })).ToDictionary(x => x.Code, x => x.N, StringComparer.Ordinal);
    }

    internal static byte[] RowVersion(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) throw new RowVersionRequiredException();
        try { return Convert.FromBase64String(text); }
        catch (FormatException) { throw ValidationException.For("rowVersion", "rowVersion không hợp lệ."); }
    }
}
