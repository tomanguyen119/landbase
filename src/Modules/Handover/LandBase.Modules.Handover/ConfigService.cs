using LandBase.Modules.Handover.Contracts;
using LandBase.Modules.Project.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Modules.Handover;

public sealed record DefectCategoryRequest(string? CategoryCode, string? CategoryName, string? ParentCode, string? DefaultSeverity, short? SlaDays,
    bool? IsActive, string? RowVersion = null);
public sealed record DefectCategoryDto(long Id, string CategoryCode, string CategoryName, string? ParentCode, string DefaultSeverity, short? SlaDays,
    bool IsActive, string RowVersion);

public sealed record ChecklistItemInput(short? SeqNo, string? AreaCode, string? ItemCode, string? ItemName, string? Criteria, string? ResultType, string? Unit,
    decimal? MinValue, decimal? MaxValue, string? PhotoRequired, string? DefaultCategoryCode, bool? IsMandatory);
public sealed record ChecklistTemplateRequest(string? TemplateCode, string? TemplateName, string? Purpose, long? ProjectId,
    IReadOnlyList<ChecklistItemInput>? Items, string? RowVersion = null);
public sealed record ChecklistActionRequest(string? RowVersion);
public sealed record ChecklistItemDto(long Id, short SeqNo, string AreaCode, string ItemCode, string ItemName, string? Criteria, string ResultType,
    string? Unit, decimal? MinValue, decimal? MaxValue, string PhotoRequired, string? DefaultCategoryCode, bool IsMandatory);
public sealed record ChecklistTemplateDto(long Id, string TemplateCode, int VersionNo, string TemplateName, string Purpose, long? ProjectId, string Status,
    long? ActivatedBy, DateTime? ActivatedAt, long? CreatedBy, DateTime CreatedAt, string RowVersion, IReadOnlyList<ChecklistItemDto> Items);

/// <summary>
/// Handover configuration of the tenant (10 §7.2, ADR-023): defect categories and inspection checklist templates. Nothing is seeded – the
/// tenant declares its own lists. A template is edited as a draft and activated; an active version never changes (a change is a new version,
/// activating it retires the previous one), so every inspection keeps the exact checklist it was done against.
/// </summary>
public sealed class ConfigService(IDbSession db, ICurrentUser me, IPermissionChecker permissions, IProjectAccess access, IAuditLog audit)
    : RepositoryBase(db)
{
    public const string CategoryEntity = "hdo.DefectCategory";
    public const string TemplateEntity = "hdo.ChecklistTemplate";
    internal static readonly string[] Severities = ["MINOR", "MAJOR", "CRITICAL"];
    internal static readonly string[] Purposes = ["SITE_INSPECTION", "PRE_HANDOVER_INTERNAL"];
    internal static readonly string[] ResultTypes = ["PASS_FAIL", "NUMBER", "TEXT"];
    internal static readonly string[] PhotoRules = ["NEVER", "ON_FAIL", "ALWAYS"];

    // ----------------------------------------------------------------------------------------------------------------- defect categories

    public async Task<IReadOnlyList<DefectCategoryDto>> CategoriesAsync(bool activeOnly, CancellationToken ct = default)
    {
        EnsureAny(HandoverPermissions.DefectView, HandoverPermissions.DefectManage, HandoverPermissions.ConfigManage, HandoverPermissions.InspectionPerform);
        var rows = await QueryAsync<CategoryRow>($"{CategorySelect} WHERE IsDeleted = 0 AND (@activeOnly = 0 OR IsActive = 1) ORDER BY CategoryCode;",
            new { activeOnly });
        return rows.Select(Map).ToList();
    }

    public async Task<DefectCategoryDto> CreateCategoryAsync(DefectCategoryRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(HandoverPermissions.ConfigManage);
        var code = Input.Code(r.CategoryCode, "categoryCode");
        var (name, parent, severity) = await CategoryFieldsAsync(r, code);
        var sla = Sla(r.SlaDays);
        if (await ScalarAsync<int>("SELECT COUNT(*) FROM hdo.DefectCategory WHERE CategoryCode = @code AND IsDeleted = 0;", new { code }) > 0)
            throw new BusinessRuleException("HDO_CATEGORY_EXISTS", "Mã loại lỗi đã tồn tại.");
        var id = await Db.InTransactionAsync(async () =>
        {
            var newId = await ScalarAsync<long>("""
                INSERT INTO hdo.DefectCategory (TenantId, CategoryCode, CategoryName, ParentCode, DefaultSeverity, SlaDays, IsActive, CreatedBy)
                OUTPUT INSERTED.Id VALUES (@TenantId, @code, @name, @parent, @severity, @sla, @active, @UserId);
                """, new { me.TenantId, code, name, parent, severity, sla, active = r.IsActive ?? true, me.UserId });
            await audit.WriteAsync("CREATE", CategoryEntity, newId, after: new { code, name, parent, severity, sla }, ct: ct);
            return newId;
        }, ct: ct);
        return await CategoryAsync(id);
    }

    public async Task<DefectCategoryDto> UpdateCategoryAsync(long id, DefectCategoryRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(HandoverPermissions.ConfigManage);
        var rv = Input.RowVersion(r.RowVersion);
        var before = await CategoryAsync(id);
        var (name, parent, severity) = await CategoryFieldsAsync(r, before.CategoryCode);
        var sla = Sla(r.SlaDays);
        var active = r.IsActive ?? before.IsActive;
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE hdo.DefectCategory SET CategoryName = @name, ParentCode = @parent, DefaultSeverity = @severity, SlaDays = @sla, IsActive = @active,
                        UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND RowVersion = @rv AND IsDeleted = 0;
                    """, new { name, parent, severity, sla, active, me.UserId, id, rv }) == 0)
                throw new ConcurrencyConflictException();
            await audit.WriteAsync("UPDATE", CategoryEntity, id, before: before, after: new { name, parent, severity, sla, active }, ct: ct);
        }, ct: ct);
        return await CategoryAsync(id);
    }

    internal async Task<DefectCategoryDto?> FindCategoryAsync(string code) =>
        (await FirstAsync<CategoryRow>($"{CategorySelect} WHERE CategoryCode = @code AND IsDeleted = 0;", new { code })) is { } c ? Map(c) : null;

    private async Task<(string Name, string? Parent, string Severity)> CategoryFieldsAsync(DefectCategoryRequest r, string code)
    {
        var name = Input.Text(r.CategoryName, "categoryName", 200);
        var parent = string.IsNullOrWhiteSpace(r.ParentCode) ? null : Input.Code(r.ParentCode, "parentCode");
        if (parent == code) throw ValidationException.For("parentCode", "Loại cha không được là chính nó.");
        if (parent is not null && await FindCategoryAsync(parent) is null) throw ValidationException.For("parentCode", "Loại cha không tồn tại.");
        var severity = Input.OneOf(r.DefaultSeverity ?? "MINOR", "defaultSeverity", Severities);
        return (name, parent, severity);
    }

    private static short? Sla(short? days) =>
        days is null or (>= 1 and <= 365) ? days : throw ValidationException.For("slaDays", "Số ngày xử lý từ 1 đến 365.");

    private async Task<DefectCategoryDto> CategoryAsync(long id) =>
        (await FirstAsync<CategoryRow>($"{CategorySelect} WHERE Id = @id AND IsDeleted = 0;", new { id })) is { } c ? Map(c)
            : throw new NotFoundException("Loại lỗi", id);

    private static DefectCategoryDto Map(CategoryRow c) =>
        new(c.Id, c.CategoryCode, c.CategoryName, c.ParentCode, c.DefaultSeverity, c.SlaDays, c.IsActive, Convert.ToBase64String(c.RowVersion));

    private const string CategorySelect = "SELECT Id, CategoryCode, CategoryName, ParentCode, DefaultSeverity, SlaDays, IsActive, RowVersion FROM hdo.DefectCategory";

    private sealed record CategoryRow(long Id, string CategoryCode, string CategoryName, string? ParentCode, string DefaultSeverity, short? SlaDays,
        bool IsActive, byte[] RowVersion);

    // ----------------------------------------------------------------------------------------------------------------- checklist templates

    public async Task<IReadOnlyList<ChecklistTemplateDto>> TemplatesAsync(string? status, string? purpose, CancellationToken ct = default)
    {
        EnsureAny(HandoverPermissions.ConfigManage, HandoverPermissions.InspectionPerform, HandoverPermissions.PlanView);
        var p = new { status = Input.OptionalOneOf(status, "status", ["DRAFT", "ACTIVE", "RETIRED"]), purpose = Input.OptionalOneOf(purpose, "purpose", Purposes) };
        var rows = (await QueryAsync<TemplateRow>($"""
            {TemplateSelect} WHERE IsDeleted = 0 AND (@status IS NULL OR Status = @status) AND (@purpose IS NULL OR Purpose = @purpose)
            ORDER BY TemplateCode, VersionNo DESC;
            """, p)).ToList();
        var list = new List<ChecklistTemplateDto>();
        foreach (var t in rows) list.Add(Map(t, await ItemsAsync(t.Id)));
        return list;
    }

    public async Task<ChecklistTemplateDto> TemplateAsync(long id, CancellationToken ct = default)
    {
        EnsureAny(HandoverPermissions.ConfigManage, HandoverPermissions.InspectionPerform, HandoverPermissions.PlanView);
        return await LoadTemplateAsync(id);
    }

    /// <summary>Creates a draft: a new code starts at version 1, an existing code gets the next version (copy of nothing – the request carries the items).</summary>
    public async Task<ChecklistTemplateDto> CreateTemplateAsync(ChecklistTemplateRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(HandoverPermissions.ConfigManage);
        var code = Input.Code(r.TemplateCode, "templateCode");
        var name = Input.Text(r.TemplateName, "templateName", 200);
        var purpose = Input.OneOf(r.Purpose, "purpose", Purposes);
        await ProjectAsync(r.ProjectId, ct);
        var items = await ItemsInputAsync(r.Items);
        var id = await Db.InTransactionAsync(async () =>
        {
            if (await ScalarAsync<int>("SELECT COUNT(*) FROM hdo.ChecklistTemplate WITH (UPDLOCK, HOLDLOCK) WHERE TemplateCode = @code AND Status = 'DRAFT' AND IsDeleted = 0;",
                    new { code }) > 0)
                throw new BusinessRuleException("HDO_TEMPLATE_DRAFT_EXISTS", "Mẫu này đang có một bản nháp – sửa bản nháp đó.");
            var existing = await FirstAsync<(int Version, string Purpose)>("""
                SELECT TOP (1) VersionNo, Purpose FROM hdo.ChecklistTemplate WHERE TemplateCode = @code AND IsDeleted = 0 ORDER BY VersionNo DESC;
                """, new { code });
            if (existing != default && existing.Purpose != purpose)
                throw ValidationException.For("purpose", "Phiên bản mới phải cùng mục đích với mẫu đã có.");
            var version = existing == default ? 1 : existing.Version + 1;
            var newId = await ScalarAsync<long>("""
                INSERT INTO hdo.ChecklistTemplate (TenantId, TemplateCode, VersionNo, TemplateName, Purpose, ProjectId, Status, CreatedBy)
                OUTPUT INSERTED.Id VALUES (@TenantId, @code, @version, @name, @purpose, @ProjectId, 'DRAFT', @UserId);
                """, new { me.TenantId, code, version, name, purpose, r.ProjectId, me.UserId });
            await InsertItemsAsync(newId, items);
            await audit.WriteAsync("CREATE", TemplateEntity, newId, after: new { code, version, name, purpose, r.ProjectId, items = items.Count }, ct: ct);
            return newId;
        }, ct: ct);
        return await LoadTemplateAsync(id);
    }

    /// <summary>Replaces name, project and items of a draft (the database refuses any change to an active version).</summary>
    public async Task<ChecklistTemplateDto> UpdateTemplateAsync(long id, ChecklistTemplateRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(HandoverPermissions.ConfigManage);
        var rv = Input.RowVersion(r.RowVersion);
        var t = await LoadTemplateAsync(id);
        if (t.Status != "DRAFT") throw new BusinessRuleException("HDO_TEMPLATE_NOT_DRAFT", "Chỉ sửa mẫu ở trạng thái nháp – tạo phiên bản mới.");
        var name = Input.Text(r.TemplateName, "templateName", 200);
        await ProjectAsync(r.ProjectId, ct);
        var items = await ItemsInputAsync(r.Items);
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE hdo.ChecklistTemplate SET TemplateName = @name, ProjectId = @ProjectId, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = 'DRAFT' AND RowVersion = @rv;
                    """, new { name, r.ProjectId, me.UserId, id, rv }) == 0)
                throw new ConcurrencyConflictException();
            // Items of a draft are replaced (the database allows deleting items of a draft only – drafts are not evidence).
            await ExecAsync("DELETE FROM hdo.ChecklistTemplateItem WHERE TemplateId = @id;", new { id });
            await InsertItemsAsync(id, items);
            await audit.WriteAsync("UPDATE", TemplateEntity, id, before: new { t.TemplateName, t.ProjectId, items = t.Items.Count },
                after: new { name, r.ProjectId, items = items.Count }, ct: ct);
        }, ct: ct);
        return await LoadTemplateAsync(id);
    }

    /// <summary>Activates a draft; the previously active version of the same code is retired in the same transaction.</summary>
    public async Task<ChecklistTemplateDto> ActivateTemplateAsync(long id, ChecklistActionRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(HandoverPermissions.ConfigManage);
        var rv = Input.RowVersion(r.RowVersion);
        var t = await LoadTemplateAsync(id);
        if (t.Status != "DRAFT") throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ kích hoạt mẫu nháp.");
        if (t.Items.Count == 0) throw new BusinessRuleException("HDO_TEMPLATE_EMPTY", "Mẫu chưa có hạng mục kiểm tra.");
        await Db.InTransactionAsync(async () =>
        {
            var retired = await QueryAsync<long>("""
                SELECT Id FROM hdo.ChecklistTemplate WITH (UPDLOCK, HOLDLOCK) WHERE TemplateCode = @TemplateCode AND Status = 'ACTIVE' AND IsDeleted = 0;
                """, new { t.TemplateCode });
            await ExecAsync("UPDATE hdo.ChecklistTemplate SET Status = 'RETIRED', UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId WHERE Id IN @ids;",
                new { ids = retired.DefaultIfEmpty(-1).ToArray(), me.UserId });
            if (await ExecAsync("""
                    UPDATE hdo.ChecklistTemplate SET Status = 'ACTIVE', ActivatedBy = @UserId, ActivatedAt = SYSUTCDATETIME(), UpdatedAt = SYSUTCDATETIME(),
                        UpdatedBy = @UserId
                    WHERE Id = @id AND Status = 'DRAFT' AND RowVersion = @rv;
                    """, new { me.UserId, id, rv }) == 0)
                throw new ConcurrencyConflictException();
            await audit.WriteAsync("ACTIVATE", TemplateEntity, id, before: new { t.Status }, after: new { Status = "ACTIVE", retired }, ct: ct);
        }, ct: ct);
        return await LoadTemplateAsync(id);
    }

    public async Task<ChecklistTemplateDto> RetireTemplateAsync(long id, ChecklistActionRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(HandoverPermissions.ConfigManage);
        var rv = Input.RowVersion(r.RowVersion);
        var t = await LoadTemplateAsync(id);
        if (t.Status != "ACTIVE") throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ ngừng dùng mẫu đang áp dụng.");
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE hdo.ChecklistTemplate SET Status = 'RETIRED', UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId WHERE Id = @id AND Status = 'ACTIVE' AND RowVersion = @rv;
                    """, new { me.UserId, id, rv }) == 0)
                throw new ConcurrencyConflictException();
            await audit.WriteAsync("RETIRE", TemplateEntity, id, before: new { t.Status }, after: new { Status = "RETIRED" }, ct: ct);
        }, ct: ct);
        return await LoadTemplateAsync(id);
    }

    internal async Task<ChecklistTemplateDto> LoadTemplateAsync(long id)
    {
        var t = await FirstAsync<TemplateRow>($"{TemplateSelect} WHERE Id = @id AND IsDeleted = 0;", new { id });
        return t is null ? throw new NotFoundException("Mẫu checklist", id) : Map(t, await ItemsAsync(id));
    }

    private async Task ProjectAsync(long? projectId, CancellationToken ct)
    {
        if (projectId is { } p && !(await access.ForPermissionAsync(HandoverPermissions.ConfigManage, ct)).Allows(p))
            throw ValidationException.For("projectId", "Dự án không tồn tại hoặc ngoài phạm vi.");
    }

    private async Task<List<ChecklistItemInput>> ItemsInputAsync(IReadOnlyList<ChecklistItemInput>? input)
    {
        var items = input ?? [];
        if (items.Count > 300) throw ValidationException.For("items", "Tối đa 300 hạng mục.");
        var list = new List<ChecklistItemInput>();
        short seq = 0;
        foreach (var x in items)
        {
            seq++;
            var f = $"items[{seq - 1}]";
            var type = Input.OneOf(x.ResultType ?? "PASS_FAIL", $"{f}.resultType", ResultTypes);
            if (type != "NUMBER" && (x.MinValue is not null || x.MaxValue is not null))
                throw ValidationException.For($"{f}.minValue", "Ngưỡng chỉ dùng cho hạng mục kiểu số.");
            if (x.MinValue is { } mn && x.MaxValue is { } mx && mx < mn) throw ValidationException.For($"{f}.maxValue", "Ngưỡng trên nhỏ hơn ngưỡng dưới.");
            string? category = null;
            if (!string.IsNullOrWhiteSpace(x.DefaultCategoryCode))
            {
                category = Input.Code(x.DefaultCategoryCode, $"{f}.defaultCategoryCode");
                if (await FindCategoryAsync(category) is not { IsActive: true }) throw ValidationException.For($"{f}.defaultCategoryCode", "Loại lỗi không tồn tại.");
            }
            list.Add(new ChecklistItemInput(x.SeqNo ?? seq, Input.Code(x.AreaCode, $"{f}.areaCode"), Input.Code(x.ItemCode, $"{f}.itemCode"),
                Input.Text(x.ItemName, $"{f}.itemName", 255), Input.Optional(x.Criteria, $"{f}.criteria", 2000), type, Input.Optional(x.Unit, $"{f}.unit", 20),
                x.MinValue, x.MaxValue, Input.OneOf(x.PhotoRequired ?? "ON_FAIL", $"{f}.photoRequired", PhotoRules), category, x.IsMandatory ?? true));
        }
        if (list.GroupBy(x => x.SeqNo).Any(g => g.Count() > 1) || list.Any(x => x.SeqNo < 1)) throw ValidationException.For("items", "Số thứ tự trùng hoặc không hợp lệ.");
        if (list.GroupBy(x => x.ItemCode).Any(g => g.Count() > 1)) throw ValidationException.For("items", "Mã hạng mục trùng.");
        return list;
    }

    private async Task InsertItemsAsync(long templateId, IReadOnlyList<ChecklistItemInput> items)
    {
        foreach (var x in items)
            await ExecAsync("""
                INSERT INTO hdo.ChecklistTemplateItem (TenantId, TemplateId, SeqNo, AreaCode, ItemCode, ItemName, Criteria, ResultType, Unit, MinValue, MaxValue,
                    PhotoRequired, DefaultCategoryCode, IsMandatory, CreatedBy)
                VALUES (@TenantId, @templateId, @SeqNo, @AreaCode, @ItemCode, @ItemName, @Criteria, @ResultType, @Unit, @MinValue, @MaxValue, @PhotoRequired,
                    @DefaultCategoryCode, @IsMandatory, @UserId);
                """, new { me.TenantId, templateId, x.SeqNo, x.AreaCode, x.ItemCode, x.ItemName, x.Criteria, x.ResultType, x.Unit, x.MinValue, x.MaxValue,
                x.PhotoRequired, x.DefaultCategoryCode, x.IsMandatory, me.UserId });
    }

    internal async Task<List<ChecklistItemDto>> ItemsAsync(long templateId) =>
        (await QueryAsync<ChecklistItemDto>("""
            SELECT Id, SeqNo, AreaCode, ItemCode, ItemName, Criteria, ResultType, Unit, MinValue, MaxValue, PhotoRequired, DefaultCategoryCode, IsMandatory
            FROM hdo.ChecklistTemplateItem WHERE TemplateId = @templateId ORDER BY SeqNo;
            """, new { templateId })).ToList();

    private void EnsureAny(params string[] codes)
    {
        if (!codes.Any(permissions.Has)) permissions.Ensure(codes[0]);
    }

    private static ChecklistTemplateDto Map(TemplateRow t, IReadOnlyList<ChecklistItemDto> items) =>
        new(t.Id, t.TemplateCode, t.VersionNo, t.TemplateName, t.Purpose, t.ProjectId, t.Status, t.ActivatedBy, t.ActivatedAt, t.CreatedBy, t.CreatedAt,
            Convert.ToBase64String(t.RowVersion), items);

    private const string TemplateSelect = """
        SELECT Id, TemplateCode, VersionNo, TemplateName, Purpose, ProjectId, Status, ActivatedBy, ActivatedAt, CreatedBy, CreatedAt, RowVersion
        FROM hdo.ChecklistTemplate
        """;

    private sealed record TemplateRow(long Id, string TemplateCode, int VersionNo, string TemplateName, string Purpose, long? ProjectId, string Status,
        long? ActivatedBy, DateTime? ActivatedAt, long? CreatedBy, DateTime CreatedAt, byte[] RowVersion);
}
