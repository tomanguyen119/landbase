using System.Text.Json;
using Dapper;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Platform.Rules.BusinessModel;

public sealed record ProfileRequest(IReadOnlyList<string>? EnterpriseTypes, string? PrimaryEnterpriseType, string? Notes, string? Reason, int? ExpectedVersionNo);
public sealed record LegalEntityProfileRequest(IReadOnlyList<string>? EnterpriseTypes, string? Reason, int? ExpectedVersionNo);
public sealed record ModuleRequest(bool? Enabled, string? Reason, int? ExpectedVersionNo);
public sealed record ApplyRecommendationRequest(IReadOnlyList<string>? EnterpriseTypes, string? PrimaryEnterpriseType, string? Notes,
    bool? DisableNotRecommended, string? Reason, int? ExpectedVersionNo);

public sealed record ModuleState(string Key, string Name, string MenuGroup, string Description, bool IsCore, IReadOnlyList<string> DependsOn, bool Enabled,
    string? Reason, DateTime? ChangedAt);
public sealed record LegalEntityProfileView(long LegalEntityId, string LegalEntityCode, string LegalName, string EntityType, IReadOnlyList<string> EnterpriseTypes);
public sealed record BusinessConfigView(int VersionNo, string CatalogueVersion, IReadOnlyList<string> EnterpriseTypes, string? PrimaryEnterpriseType,
    string? Notes, DateTime? SetupCompletedAt, IReadOnlyList<ModuleState> Modules, IReadOnlyList<LegalEntityProfileView> LegalEntityProfiles);
public sealed record EnabledModulesView(int VersionNo, IReadOnlyList<string> DisabledModules);
public sealed record CatalogueView(string Version, IReadOnlyList<EnterpriseTypeDef> EnterpriseTypes, IReadOnlyList<BusinessModuleDef> Modules,
    IReadOnlyList<RoleTemplateDef> RoleTemplates);

public sealed record RecommendedModule(string Key, string Name, string MenuGroup, string Level, IReadOnlyList<string> Because, bool CurrentlyEnabled);
public sealed record SuggestedRole(string Code, string Name, string Department, bool ExistsInTenant, string AdminRoute);
public sealed record SuggestedItem(string Code, string Module, string AdminRoute);
public sealed record Recommendation(string CatalogueVersion, IReadOnlyList<string> EnterpriseTypes, IReadOnlyList<RecommendedModule> Modules,
    IReadOnlyList<string> MenuGroups, IReadOnlyList<SuggestedRole> Roles, IReadOnlyList<SuggestedItem> Workflows, IReadOnlyList<SuggestedItem> Dashboards,
    IReadOnlyList<SuggestedItem> Reports, IReadOnlyList<string> Gaps);
public sealed record ApplyResult(BusinessConfigView Config, Recommendation Recommendation, IReadOnlyList<string> Enabled, IReadOnlyList<string> Disabled);

public sealed record BusinessConfigChangeView(int VersionNo, string ChangeType, long? ScopeLegalEntityId, string? ModuleKey, JsonElement? Before,
    JsonElement After, string Reason, string CatalogueVersion, long ChangedBy, string? ChangedByName, DateTime ChangedAt);
public sealed record BusinessConfigHistoryPage(IReadOnlyList<BusinessConfigChangeView> Items, int Page, int PageSize, int Total);

/// <summary>
/// Enterprise business configuration (ADR-112): the business model(s) of the tenant, per-legal-entity models when a group runs different
/// businesses, and which business modules the menu shows. Configuration only – it never grants a permission, creates a role or workflow, changes a
/// business rule or hides data from the API (menus only; the server keeps checking permissions). Every change: core.bizconfig.manage (critical,
/// step-up, human only), a reason, the version the user saw (optimistic concurrency), one new tenant-wide version in the append-only history
/// (before / after / who / when / why) and an audit entry.
/// </summary>
public sealed class BusinessModelService(IDbSession db, ICurrentUser me, IPermissionChecker permissions, IAuditLog audit, IUserDirectory users)
    : RepositoryBase(db)
{
    public const string Entity = "core.BusinessProfile";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private sealed record ProfileRow(long Id, long? ScopeLegalEntityId, string EnterpriseTypesJson, string? PrimaryEnterpriseType, string? Notes,
        int ConfigVersionNo, DateTime? SetupCompletedAt);
    private sealed record ChangeRow(int VersionNo, string ChangeType, long? ScopeLegalEntityId, string? ModuleKey, string? BeforeJson, string AfterJson,
        string Reason, string CatalogueVersion, long ChangedBy, DateTime CreatedAt);
    private sealed record ModuleRow(string ModuleKey, bool IsEnabled, string Reason, DateTime ChangedAt);

    // ------------------------------------------------------------------ reads

    public CatalogueView Catalogue()
    {
        permissions.Ensure(PlatformPermissions.BizConfigView);
        return new(BusinessModelCatalogue.Version, BusinessModelCatalogue.EnterpriseTypes, BusinessModelCatalogue.Modules, BusinessModelCatalogue.RoleTemplates);
    }

    public async Task<BusinessConfigView> GetAsync(CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.BizConfigView);
        return await LoadViewAsync();
    }

    /// <summary>Which modules the menu hides – any internal user (the shell filters the menu with it). No permission: it reveals nothing sensitive.</summary>
    public async Task<EnabledModulesView> EnabledModulesAsync(CancellationToken ct = default)
    {
        var version = await ScalarAsync<int?>("SELECT ConfigVersionNo FROM core.BusinessProfile WHERE ScopeLegalEntityId IS NULL AND IsDeleted = 0;") ?? 0;
        var disabled = (await QueryAsync<string>("SELECT ModuleKey FROM core.BusinessModuleSetting WHERE IsEnabled = 0 AND IsDeleted = 0 ORDER BY ModuleKey;"))
            .Where(k => BusinessModelCatalogue.Module(k) is { IsCore: false }).ToList();
        return new(version, disabled);
    }

    /// <summary>Read-only: what the catalogue recommends for the enterprise types (default: the tenant's current ones). Changes nothing.</summary>
    public async Task<Recommendation> RecommendAsync(IReadOnlyList<string>? enterpriseTypes, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.BizConfigView);
        var types = enterpriseTypes is { Count: > 0 } ? NormalizeTypes(enterpriseTypes, "enterpriseTypes", allowEmpty: false)
            : (await TenantProfileAsync(lockRow: false)) is { } p ? Types(p.EnterpriseTypesJson) : [];
        if (types.Count == 0) throw ValidationException.For("enterpriseTypes", "Chọn ít nhất một loại hình doanh nghiệp.");
        return await BuildRecommendationAsync(types, await ModuleStatesAsync());
    }

    public async Task<BusinessConfigHistoryPage> HistoryAsync(int? page, int? pageSize, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.BizConfigView);
        var p = Math.Max(page ?? 1, 1);
        var size = Math.Clamp(pageSize ?? 20, 1, 100);
        var total = await ScalarAsync<int>("SELECT COUNT(*) FROM core.BusinessConfigChange;");
        var rows = (await QueryAsync<ChangeRow>("""
            SELECT VersionNo, ChangeType, ScopeLegalEntityId, ModuleKey, BeforeJson, AfterJson, Reason, CatalogueVersion, ChangedBy, CreatedAt
            FROM core.BusinessConfigChange ORDER BY VersionNo DESC OFFSET @skip ROWS FETCH NEXT @size ROWS ONLY;
            """, new { skip = (p - 1) * size, size })).ToList();
        var names = (await users.GetUsersAsync(rows.Select(r => r.ChangedBy).Distinct().ToList(), ct)).ToDictionary(u => u.Id, u => u.FullName);
        return new(rows.Select(r => new BusinessConfigChangeView(r.VersionNo, r.ChangeType, r.ScopeLegalEntityId, r.ModuleKey,
            r.BeforeJson is null ? null : Parse(r.BeforeJson), Parse(r.AfterJson), r.Reason, r.CatalogueVersion, r.ChangedBy,
            names.GetValueOrDefault(r.ChangedBy), r.CreatedAt)).ToList(), p, size, total);
    }

    // ------------------------------------------------------------------ changes

    public async Task<BusinessConfigView> SetProfileAsync(ProfileRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.BizConfigManage);
        var types = NormalizeTypes(r.EnterpriseTypes, "enterpriseTypes", allowEmpty: false);
        var primary = Primary(r.PrimaryEnterpriseType, types);
        var notes = Notes(r.Notes);
        var reason = Reason(r.Reason);
        var expected = Expected(r.ExpectedVersionNo);
        await Db.InTransactionAsync(async () =>
        {
            var p = await LockTenantProfileAsync(expected);
            var before = new { enterpriseTypes = Types(p.EnterpriseTypesJson), primaryEnterpriseType = p.PrimaryEnterpriseType, notes = p.Notes };
            var after = new { enterpriseTypes = types, primaryEnterpriseType = primary, notes };
            if (JsonSerializer.Serialize(before, Json) == JsonSerializer.Serialize(after, Json)) return;
            var version = await BumpAsync(p, types, primary, notes, completeSetup: false);
            await RecordAsync(version, "PROFILE", null, null, before, after, reason, p.Id, ct);
        }, ct: ct);
        return await LoadViewAsync();
    }

    /// <summary>A legal entity of a group that runs a different business (e.g. the distribution company). Empty list = same as the tenant.</summary>
    public async Task<BusinessConfigView> SetLegalEntityProfileAsync(long legalEntityId, LegalEntityProfileRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.BizConfigManage);
        var types = NormalizeTypes(r.EnterpriseTypes, "enterpriseTypes", allowEmpty: true);
        var reason = Reason(r.Reason);
        var expected = Expected(r.ExpectedVersionNo);
        if (await ScalarAsync<int>("SELECT COUNT(*) FROM core.LegalEntity WHERE Id = @legalEntityId AND IsDeleted = 0;", new { legalEntityId }) == 0)
            throw new NotFoundException("Pháp nhân", legalEntityId);
        await Db.InTransactionAsync(async () =>
        {
            var p = await LockTenantProfileAsync(expected);
            var row = await FirstAsync<ProfileRow>("""
                SELECT Id, ScopeLegalEntityId, EnterpriseTypesJson, PrimaryEnterpriseType, Notes, ConfigVersionNo, SetupCompletedAt
                FROM core.BusinessProfile WITH (UPDLOCK, HOLDLOCK) WHERE ScopeLegalEntityId = @legalEntityId AND IsDeleted = 0;
                """, new { legalEntityId });
            var before = row is null ? [] : Types(row.EnterpriseTypesJson);
            if (before.SequenceEqual(types)) return;
            if (row is not null && types.Count == 0)
                await ExecAsync("UPDATE core.BusinessProfile SET IsDeleted = 1, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId WHERE Id = @Id;",
                    new { me.UserId, row.Id });
            else if (row is not null)
                await ExecAsync("""
                    UPDATE core.BusinessProfile SET EnterpriseTypesJson = @json, PrimaryEnterpriseType = @primary, CatalogueVersion = @cv,
                           UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId WHERE Id = @Id;
                    """, new { json = JsonSerializer.Serialize(types), primary = types[0], cv = BusinessModelCatalogue.Version, me.UserId, row.Id });
            else
                await ExecAsync("""
                    INSERT INTO core.BusinessProfile (TenantId, ScopeLegalEntityId, EnterpriseTypesJson, PrimaryEnterpriseType, CatalogueVersion, CreatedBy)
                    VALUES (@TenantId, @legalEntityId, @json, @primary, @cv, @UserId);
                    """, new { me.TenantId, legalEntityId, json = JsonSerializer.Serialize(types), primary = types[0], cv = BusinessModelCatalogue.Version,
                        me.UserId });
            var version = await BumpAsync(p, null, null, null, completeSetup: false);
            await RecordAsync(version, "LEGAL_ENTITY_PROFILE", legalEntityId, null, new { enterpriseTypes = before }, new { enterpriseTypes = types },
                reason, p.Id, ct);
        }, ct: ct);
        return await LoadViewAsync();
    }

    public async Task<BusinessConfigView> SetModuleAsync(string key, ModuleRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.BizConfigManage);
        var module = BusinessModelCatalogue.Module(key) ?? throw new NotFoundException("Phân hệ", key);
        if (r.Enabled is not { } enabled) throw ValidationException.For("enabled", "Bắt buộc chọn bật hoặc tắt.");
        var reason = Reason(r.Reason);
        var expected = Expected(r.ExpectedVersionNo);
        if (module.IsCore && !enabled)
            throw new BusinessRuleException("BIZCONFIG_CORE_MODULE", $"Phân hệ \"{module.Name}\" là phân hệ lõi, không tắt được.");
        await Db.InTransactionAsync(async () =>
        {
            var p = await LockTenantProfileAsync(expected);
            var states = await ModuleRowsAsync(lockRows: true);
            bool IsOn(string k) => !states.TryGetValue(k, out var s) || s.IsEnabled;
            if (IsOn(key) == enabled) return;
            if (enabled)
            {
                var off = module.DependsOn.Where(d => !IsOn(d)).ToList();
                if (off.Count > 0)
                    throw new BusinessRuleException("BIZCONFIG_MODULE_DEPENDENCY_DISABLED",
                        $"Phải bật trước: {string.Join(", ", off.Select(Name))}.", new Dictionary<string, string[]> { ["dependsOn"] = off.ToArray() });
            }
            else
            {
                var dependents = BusinessModelCatalogue.Modules.Where(m => m.DependsOn.Contains(key) && IsOn(m.Key)).Select(m => m.Key).ToList();
                if (dependents.Count > 0)
                    throw new BusinessRuleException("BIZCONFIG_MODULE_REQUIRED_BY",
                        $"Đang được dùng bởi: {string.Join(", ", dependents.Select(Name))} – tắt các phân hệ đó trước.",
                        new Dictionary<string, string[]> { ["requiredBy"] = dependents.ToArray() });
            }
            await UpsertModuleAsync(key, enabled, reason, states.ContainsKey(key));
            var version = await BumpAsync(p, null, null, null, completeSetup: false);
            await RecordAsync(version, "MODULE", null, key, new { enabled = !enabled }, new { enabled }, reason, p.Id, ct);
        }, ct: ct);
        return await LoadViewAsync();
    }

    /// <summary>
    /// Sets the enterprise types and enables the recommended modules (with their dependencies). With DisableNotRecommended, the other non-core modules
    /// are turned off. Never creates roles or workflows, never grants permissions: those come back as suggestions with links to their screens.
    /// </summary>
    public async Task<ApplyResult> ApplyRecommendationAsync(ApplyRecommendationRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.BizConfigManage);
        var types = NormalizeTypes(r.EnterpriseTypes, "enterpriseTypes", allowEmpty: false);
        var primary = Primary(r.PrimaryEnterpriseType, types);
        var notes = Notes(r.Notes);
        var reason = Reason(r.Reason);
        var expected = Expected(r.ExpectedVersionNo);
        var wanted = WantedModules(types);
        List<string> turnedOn = [], turnedOff = [];
        await Db.InTransactionAsync(async () =>
        {
            var p = await LockTenantProfileAsync(expected);
            var states = await ModuleRowsAsync(lockRows: true);
            bool IsOn(string k) => !states.TryGetValue(k, out var s) || s.IsEnabled;
            foreach (var m in BusinessModelCatalogue.Modules)
            {
                var target = m.IsCore || wanted.Contains(m.Key) || (!(r.DisableNotRecommended ?? false) && IsOn(m.Key));
                if (target == IsOn(m.Key)) continue;
                await UpsertModuleAsync(m.Key, target, reason, states.ContainsKey(m.Key));
                (target ? turnedOn : turnedOff).Add(m.Key);
            }
            var before = new { enterpriseTypes = Types(p.EnterpriseTypesJson), primaryEnterpriseType = p.PrimaryEnterpriseType, notes = p.Notes,
                disabledModules = BusinessModelCatalogue.Modules.Where(m => !IsOn(m.Key)).Select(m => m.Key).ToList() };
            var after = new { enterpriseTypes = types, primaryEnterpriseType = primary, notes, enabled = turnedOn, disabled = turnedOff };
            var version = await BumpAsync(p, types, primary, notes, completeSetup: true);
            await RecordAsync(version, "APPLY_RECOMMENDATION", null, null, before, after, reason, p.Id, ct);
        }, ct: ct);
        var view = await LoadViewAsync();
        return new(view, await BuildRecommendationAsync(types, view.Modules), turnedOn, turnedOff);
    }

    // ------------------------------------------------------------------ helpers

    private static IReadOnlySet<string> WantedModules(IReadOnlyList<string> types) => BusinessModelCatalogue.WithDependencies(
        types.SelectMany(t => BusinessModelCatalogue.EnterpriseType(t)!.Required.Concat(BusinessModelCatalogue.EnterpriseType(t)!.Recommended)));

    private async Task<Recommendation> BuildRecommendationAsync(IReadOnlyList<string> types, IReadOnlyList<ModuleState> states)
    {
        var defs = types.Select(t => BusinessModelCatalogue.EnterpriseType(t)!).ToList();
        var required = BusinessModelCatalogue.WithDependencies(defs.SelectMany(d => d.Required));
        var recommended = BusinessModelCatalogue.WithDependencies(defs.SelectMany(d => d.Required.Concat(d.Recommended)));
        var modules = BusinessModelCatalogue.Modules.Select(m =>
        {
            var level = m.IsCore ? "CORE" : required.Contains(m.Key) ? "REQUIRED" : recommended.Contains(m.Key) ? "RECOMMENDED" : "OPTIONAL";
            var because = defs.Where(d => d.Required.Contains(m.Key) || d.Recommended.Contains(m.Key)).Select(d => d.Code).ToList();
            if (because.Count == 0 && level is "REQUIRED" or "RECOMMENDED") because.Add("DEPENDENCY");
            return new RecommendedModule(m.Key, m.Name, m.MenuGroup, level, because, states.FirstOrDefault(s => s.Key == m.Key)?.Enabled ?? true);
        }).ToList();
        var chosen = modules.Where(m => m.Level != "OPTIONAL").Select(m => BusinessModelCatalogue.Module(m.Key)!).ToList();
        var roleCodes = defs.SelectMany(d => d.Roles).Distinct().ToList();
        var existing = (await QueryAsync<string>("SELECT RoleCode FROM core.Role WHERE IsDeleted = 0 AND RoleCode IN @roleCodes;", new { roleCodes }))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var roles = BusinessModelCatalogue.RoleTemplates.Where(t => roleCodes.Contains(t.Code))
            .Select(t => new SuggestedRole(t.Code, t.Name, t.Department, existing.Contains(t.Code), "/app/admin/roles")).ToList();
        IReadOnlyList<SuggestedItem> Items(Func<BusinessModuleDef, IReadOnlyList<string>> pick, string route) =>
            chosen.SelectMany(m => pick(m).Select(c => new SuggestedItem(c, m.Key, route))).DistinctBy(i => i.Code).ToList();
        return new(BusinessModelCatalogue.Version, types, modules, chosen.Select(m => m.MenuGroup).Distinct().ToList(), roles,
            Items(m => m.Workflows, "/app/admin/workflows"), Items(m => m.Dashboards, "/app/dashboards"), Items(m => m.Reports, "/app/report-studio"),
            defs.SelectMany(d => d.Gaps.Select(g => $"{d.Name}: {g}")).ToList());
    }

    private async Task<BusinessConfigView> LoadViewAsync()
    {
        var p = await TenantProfileAsync(lockRow: false);
        var les = (await QueryAsync<(long LegalEntityId, string LegalEntityCode, string LegalName, string EntityType, string EnterpriseTypesJson)>("""
            SELECT le.Id, le.LegalEntityCode, le.LegalName, le.EntityType, bp.EnterpriseTypesJson
            FROM core.BusinessProfile bp JOIN core.LegalEntity le ON le.Id = bp.ScopeLegalEntityId
            WHERE bp.ScopeLegalEntityId IS NOT NULL AND bp.IsDeleted = 0 ORDER BY le.LegalEntityCode;
            """)).Select(x => new LegalEntityProfileView(x.LegalEntityId, x.LegalEntityCode, x.LegalName, x.EntityType, Types(x.EnterpriseTypesJson))).ToList();
        return new(p?.ConfigVersionNo ?? 0, BusinessModelCatalogue.Version, p is null ? [] : Types(p.EnterpriseTypesJson), p?.PrimaryEnterpriseType, p?.Notes,
            p?.SetupCompletedAt, await ModuleStatesAsync(), les);
    }

    private async Task<IReadOnlyList<ModuleState>> ModuleStatesAsync()
    {
        var rows = await ModuleRowsAsync(lockRows: false);
        return BusinessModelCatalogue.Modules.Select(m =>
        {
            var row = rows.GetValueOrDefault(m.Key);
            return new ModuleState(m.Key, m.Name, m.MenuGroup, m.Description, m.IsCore, m.DependsOn, m.IsCore || (row?.IsEnabled ?? true), row?.Reason, row?.ChangedAt);
        }).ToList();
    }

    private async Task<Dictionary<string, ModuleRow>> ModuleRowsAsync(bool lockRows) =>
        (await QueryAsync<ModuleRow>($"""
            SELECT ModuleKey, IsEnabled, Reason, COALESCE(UpdatedAt, CreatedAt) AS ChangedAt
            FROM core.BusinessModuleSetting {(lockRows ? "WITH (UPDLOCK, HOLDLOCK)" : "")} WHERE IsDeleted = 0;
            """)).ToDictionary(x => x.ModuleKey, StringComparer.Ordinal);

    private Task<ProfileRow?> TenantProfileAsync(bool lockRow) =>
        FirstAsync<ProfileRow?>($"""
            SELECT Id, ScopeLegalEntityId, EnterpriseTypesJson, PrimaryEnterpriseType, Notes, ConfigVersionNo, SetupCompletedAt
            FROM core.BusinessProfile {(lockRow ? "WITH (UPDLOCK, HOLDLOCK)" : "")} WHERE ScopeLegalEntityId IS NULL AND IsDeleted = 0;
            """);

    /// <summary>Serialises configuration changes of the tenant, creates the tenant row on first change, checks the version the user saw.</summary>
    private async Task<ProfileRow> LockTenantProfileAsync(int expected)
    {
        await Db.Connection.ExecuteAsync("""
            DECLARE @r int;
            EXEC @r = sys.sp_getapplock @Resource = @Res, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 10000;
            IF @r < 0 THROW 51966, 'BIZCONFIG_LOCK_TIMEOUT', 1;
            """, new { Res = $"bizconfig:{me.TenantId}" }, Db.Transaction);
        var p = await TenantProfileAsync(lockRow: true);
        if (p is null)
        {
            var id = await ScalarAsync<long>("""
                INSERT INTO core.BusinessProfile (TenantId, ScopeLegalEntityId, EnterpriseTypesJson, CatalogueVersion, CreatedBy)
                OUTPUT INSERTED.Id VALUES (@TenantId, NULL, N'[]', @cv, @UserId);
                """, new { me.TenantId, cv = BusinessModelCatalogue.Version, me.UserId });
            p = new ProfileRow(id, null, "[]", null, null, 0, null);
        }
        if (p.ConfigVersionNo != expected)
            throw new ConflictException(
                $"Cấu hình vừa được người khác thay đổi (phiên bản {p.ConfigVersionNo}, bạn đang xem phiên bản {expected}). Tải lại rồi thao tác lại.",
                "BIZCONFIG_VERSION_CONFLICT");
        return p;
    }

    private async Task<int> BumpAsync(ProfileRow p, IReadOnlyList<string>? types, string? primary, string? notes, bool completeSetup)
    {
        var version = p.ConfigVersionNo + 1;
        await ExecAsync($"""
            UPDATE core.BusinessProfile SET ConfigVersionNo = @version, CatalogueVersion = @cv,
                   {(types is null ? "" : "EnterpriseTypesJson = @json, PrimaryEnterpriseType = @primary, Notes = @notes,")}
                   {(completeSetup ? "SetupCompletedAt = COALESCE(SetupCompletedAt, SYSUTCDATETIME())," : "")}
                   UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
            WHERE Id = @Id;
            """, new { version, cv = BusinessModelCatalogue.Version, json = types is null ? null : JsonSerializer.Serialize(types), primary, notes, me.UserId, p.Id });
        return version;
    }

    private Task UpsertModuleAsync(string key, bool enabled, string reason, bool exists) =>
        exists
            ? ExecAsync("""
                UPDATE core.BusinessModuleSetting SET IsEnabled = @enabled, Reason = @reason, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                WHERE ModuleKey = @key AND IsDeleted = 0;
                """, new { key, enabled, reason, me.UserId })
            : ExecAsync("""
                INSERT INTO core.BusinessModuleSetting (TenantId, ModuleKey, IsEnabled, Reason, CreatedBy) VALUES (@TenantId, @key, @enabled, @reason, @UserId);
                """, new { me.TenantId, key, enabled, reason, me.UserId });

    private async Task RecordAsync(int version, string changeType, long? scopeLegalEntityId, string? moduleKey, object? before, object after, string reason,
        long profileId, CancellationToken ct)
    {
        await ExecAsync("""
            INSERT INTO core.BusinessConfigChange (TenantId, VersionNo, ChangeType, ScopeLegalEntityId, ModuleKey, BeforeJson, AfterJson, Reason,
                                                   CatalogueVersion, ChangedBy)
            VALUES (@TenantId, @version, @changeType, @scopeLegalEntityId, @moduleKey, @beforeJson, @afterJson, @reason, @cv, @UserId);
            """, new { me.TenantId, version, changeType, scopeLegalEntityId, moduleKey, beforeJson = before is null ? null : JsonSerializer.Serialize(before, Json),
                afterJson = JsonSerializer.Serialize(after, Json), reason, cv = BusinessModelCatalogue.Version, me.UserId });
        await audit.WriteAsync("UPDATE", Entity, profileId, before, new { versionNo = version, changeType, scopeLegalEntityId, moduleKey, after, reason }, ct: ct);
    }

    private static string Name(string key) => BusinessModelCatalogue.Module(key)?.Name ?? key;

    private static JsonElement Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.Clone();
    }

    private static IReadOnlyList<string> Types(string json) => JsonSerializer.Deserialize<List<string>>(json) ?? [];

    private static IReadOnlyList<string> NormalizeTypes(IReadOnlyList<string>? input, string field, bool allowEmpty)
    {
        var list = (input ?? []).Select(x => (x ?? "").Trim().ToUpperInvariant()).Where(x => x.Length > 0).Distinct().ToList();
        if (!allowEmpty && list.Count == 0) throw ValidationException.For(field, "Chọn ít nhất một loại hình doanh nghiệp.");
        var unknown = list.Where(x => BusinessModelCatalogue.EnterpriseType(x) is null).ToList();
        if (unknown.Count > 0) throw ValidationException.For(field, $"Loại hình không có trong danh mục: {string.Join(", ", unknown)}.");
        // Catalogue order, so the same choice always gives the same stored value (no spurious version on re-ordering).
        return BusinessModelCatalogue.EnterpriseTypes.Select(t => t.Code).Where(list.Contains).ToList();
    }

    private static string Primary(string? primary, IReadOnlyList<string> types)
    {
        var p = (primary ?? "").Trim().ToUpperInvariant();
        if (p.Length == 0) return types[0];
        return types.Contains(p) ? p : throw ValidationException.For("primaryEnterpriseType", "Loại hình chính phải là một trong các loại hình đã chọn.");
    }

    private static string? Notes(string? notes)
    {
        var n = notes?.Trim();
        if (n is { Length: > 1000 }) throw ValidationException.For("notes", "Tối đa 1000 ký tự.");
        return string.IsNullOrEmpty(n) ? null : n;
    }

    private static string Reason(string? reason)
    {
        var r = (reason ?? "").Trim();
        if (r.Length < 5) throw ValidationException.For("reason", "Ghi lý do thay đổi (ít nhất 5 ký tự).");
        if (r.Length > 1000) throw ValidationException.For("reason", "Tối đa 1000 ký tự.");
        return r;
    }

    private static int Expected(int? v) => v is >= 0 ? v.Value
        : throw ValidationException.For("expectedVersionNo", "Thiếu phiên bản cấu hình đang xem (tải lại trang).");
}
