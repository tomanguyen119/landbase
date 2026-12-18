using LandBase.Modules.Handover.Contracts;
using LandBase.Modules.Project.Contracts;
using LandBase.Modules.Property.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Modules.Handover;

public sealed record DefectInput(string? CategoryCode, string? Severity, string? Description, bool? BlocksHandover, string? LocationArea,
    string? LocationDetail, DateOnly? DueDate, IReadOnlyList<long>? PhotoDocumentIds);
public sealed record CreateDefectRequest(long? ItemId, string? CategoryCode, string? Severity, string? Description, bool? BlocksHandover,
    string? LocationArea, string? LocationDetail, DateOnly? DueDate, IReadOnlyList<long>? PhotoDocumentIds);
public sealed record DefectActionRequest(string? RowVersion, string? Note = null, long? ResponsibleUserId = null, DateOnly? DueDate = null,
    IReadOnlyList<long>? PhotoDocumentIds = null, bool? Pass = null);
public sealed record DefectListQuery(long? ItemId, long? PropertyId, long? ProjectId, string? Status, bool? OpenOnly, bool? BlocksHandover,
    long? ResponsibleUserId, bool? OverdueOnly, int Page = 1, int PageSize = 50);

public sealed record DefectActionDto(short SeqNo, string ActionType, string? FromStatus, string ToStatus, string? Note, long PerformedBy, DateTime CreatedAt);
public sealed record PhotoDto(long Id, string EntityType, long EntityId, long DocumentId, string Phase, string? Caption, long CreatedBy, DateTime CreatedAt);
public sealed record DefectDto(long Id, string DefectNo, long LegalEntityId, long PropertyId, string? PropertyCode, long ProjectId, long? ItemId, string Source,
    long? InspectionId, long? InspectionResultId, string? LocationArea, string? LocationDetail, string CategoryCode, string Description, string Severity,
    bool BlocksHandover, long? ResponsibleUserId, DateOnly? DueDate, bool IsOverdue, string Status, long? LastFixedBy, long? VerifiedBy, DateTime? VerifiedAt,
    DateTime? ClosedAt, string? CloseNote, long? CreatedBy, DateTime CreatedAt, string RowVersion, IReadOnlyList<DefectActionDto> Actions,
    IReadOnlyList<PhotoDto> Photos);

/// <summary>
/// Defects of a handover (punch list, 10 §8.4, ADR-023). A defect belongs to one handover attempt and is recorded from an inspection result or
/// directly; its category, severity and whether it blocks the handover are fixed at recording (a wrong record is cancelled by someone else).
/// The fix needs photos "after"; the verification is by a person other than the last fixer (CHECK + service); closing needs the customer's
/// confirmation noted. Opening / closing moves the property's open-defect counter in the same transaction, and closing the last defect of a
/// unit handed over with defects completes that handover (date unchanged).
/// </summary>
public sealed class DefectService(IDbSession db, ICurrentUser me, IPermissionChecker permissions, IProjectAccess access, HandoverService items,
    ConfigService config, IPropertySalesDirectory properties, IPropertyCounters counters, IDocumentDirectory documents, IUserDirectory users, IOutbox outbox,
    IAuditLog audit, IClock clock) : RepositoryBase(db)
{
    public const string Entity = "hdo.Defect";
    internal static readonly string[] Statuses =
        ["NEW", "ASSIGNED", "IN_PROGRESS", "AWAITING_VERIFICATION", "DONE", "FAILED_VERIFICATION", "ON_HOLD", "CLOSED", "CANCELLED"];
    internal static readonly string[] Closed = ["CLOSED", "CANCELLED"];

    /// <summary>Records a defect directly on a handover attempt (source OTHER) – e.g. reported by the customer during the visit.</summary>
    public async Task<DefectDto> CreateAsync(CreateDefectRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(HandoverPermissions.DefectManage);
        var item = await items.ItemRefAsync(Input.Required(r.ItemId, "itemId"), HandoverPermissions.DefectManage, ct);
        var input = new DefectInput(r.CategoryCode, r.Severity, r.Description, r.BlocksHandover, r.LocationArea, r.LocationDetail, r.DueDate, r.PhotoDocumentIds);
        var id = await Db.InTransactionAsync(() => RecordAsync(item, "OTHER", null, null, input, null, ct), ct: ct);
        return await GetAsync(id, ct);
    }

    /// <summary>
    /// Records a defect of an active attempt that is not yet handed over (inside the caller's transaction when there is one). Photos are
    /// documents of the same legal entity, attached as "before".
    /// </summary>
    internal async Task<long> RecordAsync(ItemRef item, string source, long? inspectionId, long? resultId, DefectInput d, string? defaultCategory,
        CancellationToken ct)
    {
        if (!item.IsActive || item.Status is "HANDED_OVER_WITH_DEFECTS" or "HANDED_OVER")
            throw new BusinessRuleException("HDO_ITEM_CLOSED", "Lần bàn giao đã hoàn tất – lỗi sau bàn giao thuộc bảo hành (lát sau).");
        var code = Input.Code(string.IsNullOrWhiteSpace(d.CategoryCode) ? defaultCategory : d.CategoryCode, "categoryCode");
        var category = await config.FindCategoryAsync(code);
        if (category is not { IsActive: true }) throw ValidationException.For("categoryCode", "Loại lỗi không tồn tại hoặc đã ngừng dùng.");
        var severity = Input.OneOf(d.Severity ?? category.DefaultSeverity, "severity", ConfigService.Severities);
        var description = Input.Text(d.Description, "description", 2000);
        var area = string.IsNullOrWhiteSpace(d.LocationArea) ? null : Input.Code(d.LocationArea, "locationArea");
        var detail = Input.Optional(d.LocationDetail, "locationDetail", 255);
        var today = clock.BusinessToday;
        if (d.DueDate is { } due && due < today) throw ValidationException.For("dueDate", "Hạn xử lý không được ở quá khứ.");
        var dueDate = d.DueDate ?? (category.SlaDays is { } sla ? today.AddDays(sla) : null);
        var photos = await PhotosAsync(d.PhotoDocumentIds, item.LegalEntityId, "photoDocumentIds", ct);
        var blocks = d.BlocksHandover ?? false;
        return await Db.InTransactionAsync(async () =>
        {
            var no = $"LOI{await ScalarAsync<long>("SELECT NEXT VALUE FOR hdo.DefectNo;"):000000}";
            var id = await ScalarAsync<long>("""
                INSERT INTO hdo.Defect (TenantId, LegalEntityId, DefectNo, PropertyId, ProjectId, ItemId, Source, InspectionId, InspectionResultId, LocationArea,
                    LocationDetail, CategoryCode, Description, Severity, BlocksHandover, DueDate, Status, CreatedBy)
                OUTPUT INSERTED.Id
                VALUES (@TenantId, @LegalEntityId, @no, @PropertyId, @ProjectId, @itemId, @source, @inspectionId, @resultId, @area, @detail, @code, @description,
                    @severity, @blocks, @dueDate, 'NEW', @UserId);
                """, new { me.TenantId, item.LegalEntityId, no, item.PropertyId, item.ProjectId, itemId = item.Id, source, inspectionId, resultId, area, detail,
                code, description, severity, blocks, dueDate, me.UserId });
            await ActionAsync(id, "CREATE", null, "NEW", null);
            foreach (var doc in photos) await PhotoAsync("DEFECT", id, doc, "BEFORE");
            await counters.AdjustOpenDefectsAsync(item.PropertyId, 1, ct);
            await outbox.EnqueueAsync(new HandoverDefectRecorded(me.TenantId, item.LegalEntityId, id, item.PropertyId, item.Id, code, severity, blocks,
                clock.UtcNow), ct);
            await audit.WriteAsync("CREATE", Entity, id, after: new { no, itemId = item.Id, source, inspectionId, code, severity, blocks, dueDate, photos = photos.Count },
                legalEntityId: item.LegalEntityId, ct: ct);
            return id;
        }, ct: ct);
    }

    public async Task<DefectDto> GetAsync(long id, CancellationToken ct = default)
    {
        permissions.Ensure(HandoverPermissions.DefectView);
        var d = await LoadAsync(id, HandoverPermissions.DefectView, ct);
        var actions = (await QueryAsync<DefectActionDto>("""
            SELECT SeqNo, ActionType, FromStatus, ToStatus, Note, PerformedBy, CreatedAt FROM hdo.DefectAction WHERE DefectId = @id ORDER BY SeqNo;
            """, new { id })).ToList();
        var actionIds = await QueryAsync<long>("SELECT Id FROM hdo.DefectAction WHERE DefectId = @id;", new { id });
        var photos = (await QueryAsync<PhotoDto>("""
            SELECT Id, EntityType, EntityId, DocumentId, Phase, Caption, CreatedBy, CreatedAt FROM hdo.Photo
            WHERE (EntityType = 'DEFECT' AND EntityId = @id) OR (EntityType = 'DEFECT_ACTION' AND EntityId IN @actionIds)
               OR (EntityType = 'INSPECTION_RESULT' AND EntityId = @resultId)
            ORDER BY Id;
            """, new { id, actionIds = actionIds.DefaultIfEmpty(-1).ToArray(), resultId = d.InspectionResultId ?? -1 })).ToList();
        var codes = await properties.CodesAsync([d.PropertyId], ct);
        return Map(d, codes.GetValueOrDefault(d.PropertyId), actions, photos);
    }

    public async Task<PagedResult<DefectDto>> ListAsync(DefectListQuery q, CancellationToken ct = default)
    {
        permissions.Ensure(HandoverPermissions.DefectView);
        var scope = await access.ForPermissionAsync(HandoverPermissions.DefectView, ct);
        var page = Math.Max(1, q.Page);
        var size = Math.Clamp(q.PageSize, 1, 200);
        var p = new
        {
            q.ItemId, q.PropertyId, q.ProjectId, q.ResponsibleUserId, status = Input.OptionalOneOf(q.Status, "status", Statuses), open = q.OpenOnly == true,
            blocks = q.BlocksHandover, overdue = q.OverdueOnly == true, today = clock.BusinessToday, all = scope.All,
            projectIds = scope.ProjectIds.DefaultIfEmpty(-1).ToArray(), skip = (page - 1) * size, size,
        };
        const string where = """
            WHERE d.IsDeleted = 0 AND (@all = 1 OR d.ProjectId IN @projectIds) AND (@ItemId IS NULL OR d.ItemId = @ItemId)
              AND (@PropertyId IS NULL OR d.PropertyId = @PropertyId) AND (@ProjectId IS NULL OR d.ProjectId = @ProjectId)
              AND (@ResponsibleUserId IS NULL OR d.ResponsibleUserId = @ResponsibleUserId) AND (@status IS NULL OR d.Status = @status)
              AND (@open = 0 OR d.Status NOT IN ('CLOSED', 'CANCELLED')) AND (@blocks IS NULL OR d.BlocksHandover = @blocks)
              AND (@overdue = 0 OR (d.DueDate < @today AND d.Status NOT IN ('DONE', 'CLOSED', 'CANCELLED')))
            """;
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) FROM hdo.Defect d {where};", p);
        var rows = (await QueryAsync<Row>($"{Select} {where} ORDER BY d.BlocksHandover DESC, d.DueDate, d.Id OFFSET @skip ROWS FETCH NEXT @size ROWS ONLY;", p))
            .ToList();
        var codes = await properties.CodesAsync(rows.Select(x => x.PropertyId).Distinct().ToList(), ct);
        return new PagedResult<DefectDto>(rows.Select(x => Map(x, codes.GetValueOrDefault(x.PropertyId), [], [])).ToList(), page, size, total);
    }

    // ----------------------------------------------------------------------------------------------------------------- lifecycle

    /// <summary>Assigns (or re-assigns) the person responsible; the due date defaults to the category's SLA when the defect has none.</summary>
    public async Task<DefectDto> AssignAsync(long id, DefectActionRequest r, CancellationToken ct = default)
    {
        var user = Input.Required(r.ResponsibleUserId, "responsibleUserId");
        var u = (await users.GetUsersAsync([user], ct)).FirstOrDefault();
        if (u is null || !u.IsActive || u.UserType != "INTERNAL")
            throw ValidationException.For("responsibleUserId", "Người xử lý phải là người dùng nội bộ đang hoạt động.");
        if (r.DueDate is { } due && due < clock.BusinessToday) throw ValidationException.For("dueDate", "Hạn xử lý không được ở quá khứ.");
        return await StepAsync(id, r, HandoverPermissions.DefectManage, ["NEW", "ASSIGNED", "ON_HOLD"], "ASSIGNED", "ASSIGN",
            "ResponsibleUserId = @user, DueDate = COALESCE(@due, DueDate)", new { user, due = r.DueDate }, false, ct);
    }

    public Task<DefectDto> StartAsync(long id, DefectActionRequest r, CancellationToken ct = default) =>
        StepAsync(id, r, HandoverPermissions.DefectManage, ["ASSIGNED", "FAILED_VERIFICATION"], "IN_PROGRESS", "START", null, null, false, ct);

    /// <summary>The fix is done: photos "after" are required; the fixer is recorded and may not verify.</summary>
    public async Task<DefectDto> FixAsync(long id, DefectActionRequest r, CancellationToken ct = default)
    {
        if (r.PhotoDocumentIds is not { Count: > 0 }) throw ValidationException.For("photoDocumentIds", "Đính kèm ảnh sau khi sửa.");
        return await StepAsync(id, r, HandoverPermissions.DefectManage, ["IN_PROGRESS"], "AWAITING_VERIFICATION", "FIX", "LastFixedBy = @UserId",
            new { }, false, ct, photosPhase: "AFTER");
    }

    /// <summary>Verification by someone other than the last fixer: pass → DONE, fail (note required) → FAILED_VERIFICATION.</summary>
    public async Task<DefectDto> VerifyAsync(long id, DefectActionRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(HandoverPermissions.DefectVerify);
        var pass = Input.Required(r.Pass, "pass");
        if (!pass && string.IsNullOrWhiteSpace(r.Note)) throw ValidationException.For("note", "Ghi rõ lý do không đạt.");
        var d = await LoadAsync(id, HandoverPermissions.DefectVerify, ct);
        if (d.LastFixedBy == me.UserId) throw new BusinessRuleException("SOD_VIOLATION", "Người sửa lỗi không tự nghiệm thu.");
        return pass
            ? await StepAsync(id, r, HandoverPermissions.DefectVerify, ["AWAITING_VERIFICATION"], "DONE", "VERIFY_PASS",
                "VerifiedBy = @UserId, VerifiedAt = SYSUTCDATETIME()", new { }, false, ct)
            : await StepAsync(id, r, HandoverPermissions.DefectVerify, ["AWAITING_VERIFICATION"], "FAILED_VERIFICATION", "VERIFY_FAIL", null, null, false, ct);
    }

    /// <summary>Closes a verified defect on the customer's confirmation (noted, optional evidence photo). May complete a handover with defects.</summary>
    public async Task<DefectDto> CloseAsync(long id, DefectActionRequest r, CancellationToken ct = default)
    {
        var note = Input.Text(r.Note, "note", 1000);
        return await StepAsync(id, r, HandoverPermissions.DefectVerify, ["DONE"], "CLOSED", "CLOSE", "ClosedAt = SYSUTCDATETIME(), CloseNote = @note",
            new { note }, true, ct, photosPhase: "EVIDENCE");
    }

    public async Task<DefectDto> HoldAsync(long id, DefectActionRequest r, CancellationToken ct = default)
    {
        Input.Reason(r.Note, "note");
        return await StepAsync(id, r, HandoverPermissions.DefectManage, ["ASSIGNED", "IN_PROGRESS"], "ON_HOLD", "HOLD", null, null, false, ct);
    }

    public Task<DefectDto> ResumeAsync(long id, DefectActionRequest r, CancellationToken ct = default) =>
        StepAsync(id, r, HandoverPermissions.DefectManage, ["ON_HOLD"], "ASSIGNED", "RESUME", null, null, false, ct);

    /// <summary>
    /// Cancels a defect recorded by mistake, before any work: a person other than its recorder, with a reason. Not for a defect the customer
    /// signed for in the minutes – that one is fixed and closed.
    /// </summary>
    public async Task<DefectDto> CancelAsync(long id, DefectActionRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(HandoverPermissions.DefectVerify);
        var reason = Input.Reason(r.Note, "note");
        var d = await LoadAsync(id, HandoverPermissions.DefectVerify, ct);
        if (d.CreatedBy == me.UserId) throw new BusinessRuleException("SOD_VIOLATION", "Người ghi nhận lỗi không tự hủy lỗi.");
        if (d.ItemId is { } itemId && (await items.ItemRefAsync(itemId, HandoverPermissions.DefectVerify, ct)).Status == "HANDED_OVER_WITH_DEFECTS")
            throw new BusinessRuleException("HDO_DEFECT_IN_MINUTES", "Lỗi đã ghi trong biên bản bàn giao – khắc phục và đóng, không hủy.");
        return await StepAsync(id, r, HandoverPermissions.DefectVerify, ["NEW", "ASSIGNED", "ON_HOLD"], "CANCELLED", "CANCEL",
            "ClosedAt = SYSUTCDATETIME(), CloseNote = @reason", new { reason }, true, ct);
    }

    // ----------------------------------------------------------------------------------------------------------------- helpers

    private async Task<DefectDto> StepAsync(long id, DefectActionRequest r, string permission, string[] from, string to, string action, string? set,
        object? values, bool closes, CancellationToken ct, string? photosPhase = null)
    {
        permissions.Ensure(permission);
        var rv = Input.RowVersion(r.RowVersion);
        var note = Input.Optional(r.Note, "note", 2000);
        var d = await LoadAsync(id, permission, ct);
        if (!from.Contains(d.Status)) throw new BusinessRuleException("INVALID_TRANSITION", $"Không chuyển lỗi từ {d.Status} sang {to}.");
        var photos = photosPhase is null ? [] : await PhotosAsync(r.PhotoDocumentIds, d.LegalEntityId, "photoDocumentIds", ct);
        await Db.InTransactionAsync(async () =>
        {
            var p = new Dapper.DynamicParameters(values);
            p.AddDynamicParams(new { to, me.UserId, id, rv, from = d.Status });
            if (await ExecAsync($"""
                    UPDATE hdo.Defect SET Status = @to{(set is null ? "" : ", " + set)}, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = @from AND RowVersion = @rv;
                    """, p) == 0)
                throw new ConcurrencyConflictException();
            var actionId = await ActionAsync(id, action, d.Status, to, note);
            foreach (var doc in photos) await PhotoAsync("DEFECT_ACTION", actionId, doc, photosPhase!);
            if (closes)
            {
                await counters.AdjustOpenDefectsAsync(d.PropertyId, -1, ct);
                if (d.ItemId is { } itemId) await items.ClearDefectsIfDoneAsync(itemId, ct);
            }
            await audit.WriteAsync(action, Entity, id, before: new { d.Status }, after: new { Status = to, note, photos = photos.Count },
                legalEntityId: d.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    private async Task<long> ActionAsync(long defectId, string action, string? from, string to, string? note)
    {
        var seq = await ScalarAsync<short>("SELECT CAST(ISNULL(MAX(SeqNo), 0) + 1 AS smallint) FROM hdo.DefectAction WITH (UPDLOCK, HOLDLOCK) WHERE DefectId = @defectId;",
            new { defectId });
        return await ScalarAsync<long>("""
            INSERT INTO hdo.DefectAction (TenantId, DefectId, SeqNo, ActionType, FromStatus, ToStatus, Note, PerformedBy)
            OUTPUT INSERTED.Id VALUES (@TenantId, @defectId, @seq, @action, @from, @to, @note, @UserId);
            """, new { me.TenantId, defectId, seq, action, from, to, note, me.UserId });
    }

    internal Task PhotoAsync(string entityType, long entityId, long documentId, string phase) =>
        ExecAsync("""
            INSERT INTO hdo.Photo (TenantId, EntityType, EntityId, DocumentId, Phase, CreatedBy) VALUES (@TenantId, @entityType, @entityId, @documentId, @phase, @UserId);
            """, new { me.TenantId, entityType, entityId, documentId, phase, me.UserId });

    internal async Task<List<long>> PhotosAsync(IReadOnlyList<long>? ids, long legalEntityId, string field, CancellationToken ct)
    {
        var list = (ids ?? []).Distinct().ToList();
        if (list.Count > 20) throw ValidationException.For(field, "Tối đa 20 ảnh.");
        foreach (var docId in list)
        {
            var doc = await documents.GetAsync(docId, ct);
            if (doc is null || doc.LegalEntityId != legalEntityId) throw ValidationException.For(field, "Ảnh không tồn tại hoặc không thuộc pháp nhân.");
        }
        return list;
    }

    private async Task<Row> LoadAsync(long id, string permission, CancellationToken ct)
    {
        var d = await FirstAsync<Row>($"{Select} WHERE d.Id = @id AND d.IsDeleted = 0;", new { id });
        if (d is null || !(await access.ForPermissionAsync(permission, ct)).Allows(d.ProjectId)) throw new NotFoundException("Lỗi", id);
        return d;
    }

    private DefectDto Map(Row d, string? propertyCode, IReadOnlyList<DefectActionDto> actions, IReadOnlyList<PhotoDto> photos) =>
        new(d.Id, d.DefectNo, d.LegalEntityId, d.PropertyId, propertyCode, d.ProjectId, d.ItemId, d.Source, d.InspectionId, d.InspectionResultId, d.LocationArea,
            d.LocationDetail, d.CategoryCode, d.Description, d.Severity, d.BlocksHandover, d.ResponsibleUserId, d.DueDate,
            d.DueDate is { } due && due < clock.BusinessToday && d.Status is not ("DONE" or "CLOSED" or "CANCELLED"), d.Status, d.LastFixedBy, d.VerifiedBy,
            d.VerifiedAt, d.ClosedAt, d.CloseNote, d.CreatedBy, d.CreatedAt, Convert.ToBase64String(d.RowVersion), actions, photos);

    private const string Select = """
        SELECT d.Id, d.DefectNo, d.LegalEntityId, d.PropertyId, d.ProjectId, d.ItemId, d.Source, d.InspectionId, d.InspectionResultId, d.LocationArea,
               d.LocationDetail, d.CategoryCode, d.Description, d.Severity, d.BlocksHandover, d.ResponsibleUserId, d.DueDate, d.Status, d.LastFixedBy,
               d.VerifiedBy, d.VerifiedAt, d.ClosedAt, d.CloseNote, d.CreatedBy, d.CreatedAt, d.RowVersion
        FROM hdo.Defect d
        """;

    private sealed record Row(long Id, string DefectNo, long LegalEntityId, long PropertyId, long ProjectId, long? ItemId, string Source, long? InspectionId,
        long? InspectionResultId, string? LocationArea, string? LocationDetail, string CategoryCode, string Description, string Severity, bool BlocksHandover,
        long? ResponsibleUserId, DateOnly? DueDate, string Status, long? LastFixedBy, long? VerifiedBy, DateTime? VerifiedAt, DateTime? ClosedAt,
        string? CloseNote, long? CreatedBy, DateTime CreatedAt, byte[] RowVersion);
}
