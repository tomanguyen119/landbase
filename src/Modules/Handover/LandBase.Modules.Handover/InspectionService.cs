using LandBase.Modules.Handover.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Modules.Handover;

public sealed record StartInspectionRequest(long? TemplateId, string? InspectionKind, string? Note);
public sealed record InspectionResultInput(long? TemplateItemId, string? Result, decimal? NumericValue, string? TextValue, string? Note,
    IReadOnlyList<long>? PhotoDocumentIds, DefectInput? Defect);
public sealed record InspectionResultsRequest(string? RowVersion, IReadOnlyList<InspectionResultInput>? Results);
public sealed record InspectionActionRequest(string? RowVersion, string? Note = null, string? Reason = null);

public sealed record InspectionResultDto(long Id, long TemplateItemId, short SeqNo, string AreaCode, string ItemCode, string ItemName, string ResultType,
    string? Unit, decimal? MinValue, decimal? MaxValue, string PhotoRequired, bool IsMandatory, string? Result, decimal? NumericValue, string? TextValue,
    string? Note, long? CheckedBy, DateTime? CheckedAt, long? DefectId, string? DefectNo, IReadOnlyList<long> PhotoDocumentIds);
public sealed record InspectionDto(long Id, string InspectionNo, long ItemId, long PropertyId, long TemplateId, string TemplateCode, int TemplateVersionNo,
    string TemplateName, string InspectionKind, long InspectorUserId, bool CustomerPresent, DateTime StartedAt, DateTime? CompletedAt, string? Outcome,
    string Status, string? Note, string? CancelReason, string RowVersion, IReadOnlyList<InspectionResultDto> Results);

/// <summary>
/// Inspections against a checklist template (10 §8.4, ADR-023). INTERNAL_PRE_HANDOVER is the developer's own check before the customer comes;
/// WITH_CUSTOMER happens while the handover attempt is INSPECTING. Results are written while the inspection is in progress (who and when
/// by the server); a FAIL needs a note or a defect, photos as the template item requires; completing needs every mandatory item checked.
/// Outcome: FAIL when a blocking defect of the inspection is open, PASS_WITH_DEFECTS with any failed item, else PASS. Final once completed.
/// </summary>
public sealed class InspectionService(IDbSession db, ICurrentUser me, IPermissionChecker permissions, HandoverService items, ConfigService config,
    DefectService defects, IAuditLog audit) : RepositoryBase(db)
{
    public const string Entity = "hdo.Inspection";
    internal static readonly string[] Kinds = ["INTERNAL_PRE_HANDOVER", "WITH_CUSTOMER"];
    internal static readonly string[] Results = ["PASS", "FAIL", "NOT_CHECKED", "NOT_APPLICABLE"];
    internal static readonly string[] InternalStatuses =
        ["PENDING_ELIGIBILITY", "NOT_ELIGIBLE", "ELIGIBLE", "AWAITING_REGISTRATION", "SCHEDULED", "NOTIFIED", "POSTPONED", "REFUSED", "APPOINTMENT_CANCELLED"];

    public async Task<InspectionDto> StartAsync(long itemId, StartInspectionRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(HandoverPermissions.InspectionPerform);
        var item = await items.ItemRefAsync(itemId, HandoverPermissions.InspectionPerform, ct);
        var kind = Input.OneOf(r.InspectionKind, "inspectionKind", Kinds);
        if (kind == "WITH_CUSTOMER" && item.Status != "INSPECTING")
            throw new BusinessRuleException("INVALID_TRANSITION", "Kiểm tra cùng khách khi lần bàn giao đang ở bước kiểm tra hiện trạng.");
        if (kind == "INTERNAL_PRE_HANDOVER" && !InternalStatuses.Contains(item.Status))
            throw new BusinessRuleException("INVALID_TRANSITION", "Kiểm tra nội bộ trước khi kiểm tra cùng khách.");
        var t = await config.LoadTemplateAsync(Input.Required(r.TemplateId, "templateId"));
        var purpose = kind == "WITH_CUSTOMER" ? "SITE_INSPECTION" : "PRE_HANDOVER_INTERNAL";
        if (t.Status != "ACTIVE" || t.Purpose != purpose || (t.ProjectId is { } p && p != item.ProjectId))
            throw ValidationException.For("templateId", "Mẫu checklist phải đang áp dụng, đúng mục đích và đúng dự án.");
        var note = Input.Optional(r.Note, "note", 2000);
        var id = await Db.InTransactionAsync(async () =>
        {
            if (await ScalarAsync<int>("SELECT COUNT(*) FROM hdo.Inspection WITH (UPDLOCK, HOLDLOCK) WHERE ItemId = @itemId AND Status = 'IN_PROGRESS' AND IsDeleted = 0;",
                    new { itemId }) > 0)
                throw new BusinessRuleException("HDO_INSPECTION_OPEN", "Đang có một lần kiểm tra chưa kết thúc.");
            var no = $"KTHT{await ScalarAsync<long>("SELECT NEXT VALUE FOR hdo.InspectionNo;"):000000}";
            var newId = await ScalarAsync<long>("""
                INSERT INTO hdo.Inspection (TenantId, LegalEntityId, InspectionNo, ItemId, PropertyId, TemplateId, InspectionKind, InspectorUserId, CustomerPresent,
                    StartedAt, Status, Note, CreatedBy)
                OUTPUT INSERTED.Id
                VALUES (@TenantId, @LegalEntityId, @no, @itemId, @PropertyId, @templateId, @kind, @UserId, @present, SYSUTCDATETIME(), 'IN_PROGRESS', @note, @UserId);
                """, new { me.TenantId, item.LegalEntityId, no, itemId, item.PropertyId, templateId = t.Id, kind, me.UserId, present = kind == "WITH_CUSTOMER", note });
            await audit.WriteAsync("START", Entity, newId, after: new { no, itemId, templateId = t.Id, t.TemplateCode, t.VersionNo, kind },
                legalEntityId: item.LegalEntityId, ct: ct);
            return newId;
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    public async Task<InspectionDto> GetAsync(long id, CancellationToken ct = default)
    {
        if (!permissions.Has(HandoverPermissions.InspectionPerform)) permissions.Ensure(HandoverPermissions.PlanView);
        var (i, _) = await LoadAsync(id, permissions.Has(HandoverPermissions.InspectionPerform) ? HandoverPermissions.InspectionPerform : HandoverPermissions.PlanView, ct);
        var template = await config.LoadTemplateAsync(i.TemplateId);
        var stored = (await QueryAsync<StoredResult>("""
            SELECT r.Id, r.TemplateItemId, r.Result, r.NumericValue, r.TextValue, r.Note, r.CheckedBy, r.CheckedAt, r.DefectId, d.DefectNo
            FROM hdo.InspectionResult r LEFT JOIN hdo.Defect d ON d.Id = r.DefectId WHERE r.InspectionId = @id;
            """, new { id })).ToDictionary(x => x.TemplateItemId);
        var photos = (await QueryAsync<(long EntityId, long DocumentId)>("""
            SELECT EntityId, DocumentId FROM hdo.Photo WHERE EntityType = 'INSPECTION_RESULT' AND EntityId IN @ids ORDER BY Id;
            """, new { ids = stored.Values.Select(x => x.Id).DefaultIfEmpty(-1).ToArray() })).ToLookup(x => x.EntityId, x => x.DocumentId);
        var results = template.Items.Select(t =>
        {
            var s = stored.GetValueOrDefault(t.Id);
            return new InspectionResultDto(s?.Id ?? 0, t.Id, t.SeqNo, t.AreaCode, t.ItemCode, t.ItemName, t.ResultType, t.Unit, t.MinValue, t.MaxValue,
                t.PhotoRequired, t.IsMandatory, s?.Result, s?.NumericValue, s?.TextValue, s?.Note, s?.CheckedBy, s?.CheckedAt, s?.DefectId, s?.DefectNo,
                s is null ? [] : photos[s.Id].ToList());
        }).ToList();
        return new InspectionDto(i.Id, i.InspectionNo, i.ItemId, i.PropertyId, i.TemplateId, template.TemplateCode, template.VersionNo, template.TemplateName,
            i.InspectionKind, i.InspectorUserId, i.CustomerPresent, i.StartedAt, i.CompletedAt, i.Outcome, i.Status, i.Note, i.CancelReason,
            Convert.ToBase64String(i.RowVersion), results);
    }

    /// <summary>
    /// Records results (insert or replace, per template item) while in progress. A FAIL may raise a defect (category defaults to the item's);
    /// a result that raised a defect is not changed afterwards. Photos are added, never removed.
    /// </summary>
    public async Task<InspectionDto> RecordResultsAsync(long id, InspectionResultsRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(HandoverPermissions.InspectionPerform);
        var rv = Input.RowVersion(r.RowVersion);
        var (i, item) = await LoadAsync(id, HandoverPermissions.InspectionPerform, ct);
        if (i.Status != "IN_PROGRESS") throw new BusinessRuleException("INVALID_TRANSITION", "Lần kiểm tra đã kết thúc.");
        var input = r.Results ?? [];
        if (input.Count == 0 || input.Count > 300) throw ValidationException.For("results", "Từ 1 đến 300 kết quả.");
        if (input.GroupBy(x => x.TemplateItemId).Any(g => g.Count() > 1)) throw ValidationException.For("results", "Mỗi hạng mục một kết quả.");
        var template = (await config.ItemsAsync(i.TemplateId)).ToDictionary(x => x.Id);
        var existing = (await QueryAsync<StoredResult>("""
            SELECT r.Id, r.TemplateItemId, r.Result, r.NumericValue, r.TextValue, r.Note, r.CheckedBy, r.CheckedAt, r.DefectId, CAST(NULL AS nvarchar(50)) AS DefectNo
            FROM hdo.InspectionResult r WHERE r.InspectionId = @id;
            """, new { id })).ToDictionary(x => x.TemplateItemId);
        var plan = new List<(ChecklistItemDto T, string Result, decimal? Num, string? Text, string? Note, List<long> Photos, DefectInput? Defect, StoredResult? Old)>();
        var n = 0;
        foreach (var x in input)
        {
            var f = $"results[{n++}]";
            var t = x.TemplateItemId is { } tid && template.TryGetValue(tid, out var ti) ? ti : throw ValidationException.For($"{f}.templateItemId", "Hạng mục không thuộc mẫu.");
            var old = existing.GetValueOrDefault(t.Id);
            if (old?.DefectId is not null) throw new BusinessRuleException("HDO_RESULT_HAS_DEFECT", $"Hạng mục {t.ItemCode} đã sinh lỗi – không sửa kết quả.");
            var result = Input.OneOf(x.Result, $"{f}.result", Results);
            var note = Input.Optional(x.Note, $"{f}.note", 1000);
            var text = Input.Optional(x.TextValue, $"{f}.textValue", 1000);
            decimal? num = null;
            if (t.ResultType == "NUMBER" && result is "PASS" or "FAIL")
            {
                num = x.NumericValue ?? throw ValidationException.For($"{f}.numericValue", "Nhập giá trị đo.");
                var outOfRange = (t.MinValue is { } mn && num < mn) || (t.MaxValue is { } mx && num > mx);
                if (outOfRange && result == "PASS") throw ValidationException.For($"{f}.result", "Giá trị đo ngoài ngưỡng – kết quả là Không đạt.");
            }
            if (t.ResultType == "TEXT" && result is "PASS" or "FAIL" && text is null) throw ValidationException.For($"{f}.textValue", "Nhập nội dung ghi nhận.");
            if (result == "FAIL" && note is null && x.Defect is null) throw ValidationException.For($"{f}.note", "Không đạt: ghi chú hoặc ghi nhận lỗi.");
            if (result == "NOT_APPLICABLE" && note is null) throw ValidationException.For($"{f}.note", "Không áp dụng: ghi lý do.");
            if (x.Defect is not null && result != "FAIL") throw ValidationException.For($"{f}.defect", "Chỉ ghi nhận lỗi cho hạng mục không đạt.");
            var photos = await defects.PhotosAsync(x.PhotoDocumentIds, item.LegalEntityId, $"{f}.photoDocumentIds", ct);
            var hasPhotos = photos.Count > 0 || (old is not null && await ScalarAsync<int>(
                "SELECT COUNT(*) FROM hdo.Photo WHERE EntityType = 'INSPECTION_RESULT' AND EntityId = @Id;", new { old.Id }) > 0);
            if (!hasPhotos && (t.PhotoRequired == "ALWAYS" && result is "PASS" or "FAIL" || t.PhotoRequired == "ON_FAIL" && result == "FAIL"))
                throw ValidationException.For($"{f}.photoDocumentIds", $"Hạng mục {t.ItemCode} bắt buộc ảnh.");
            plan.Add((t, result, num, text, note, photos, x.Defect, old));
        }
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("UPDATE hdo.Inspection SET UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId WHERE Id = @id AND Status = 'IN_PROGRESS' AND RowVersion = @rv;",
                    new { me.UserId, id, rv }) == 0)
                throw new ConcurrencyConflictException();
            foreach (var x in plan)
            {
                long resultId;
                if (x.Old is null)
                    resultId = await ScalarAsync<long>("""
                        INSERT INTO hdo.InspectionResult (TenantId, InspectionId, TemplateItemId, Result, NumericValue, TextValue, Note, CheckedBy, CheckedAt, CreatedBy)
                        VALUES (@TenantId, @id, @templateItemId, @Result, @Num, @Text, @Note, @UserId, SYSUTCDATETIME(), @UserId);
                        SELECT CAST(SCOPE_IDENTITY() AS bigint);
                        """, new { me.TenantId, id, templateItemId = x.T.Id, x.Result, x.Num, x.Text, Note = x.Note ?? (x.Defect is null ? null : "Ghi nhận lỗi"), me.UserId });
                else
                {
                    resultId = x.Old.Id;
                    await ExecAsync("""
                        UPDATE hdo.InspectionResult SET Result = @Result, NumericValue = @Num, TextValue = @Text, Note = @Note, CheckedBy = @UserId,
                            CheckedAt = SYSUTCDATETIME(), UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                        WHERE Id = @resultId;
                        """, new { x.Result, x.Num, x.Text, Note = x.Note ?? (x.Defect is null ? null : "Ghi nhận lỗi"), me.UserId, resultId });
                }
                foreach (var doc in x.Photos) await defects.PhotoAsync("INSPECTION_RESULT", resultId, doc, "EVIDENCE");
                if (x.Defect is { } d)
                {
                    var source = i.InspectionKind == "WITH_CUSTOMER" ? "HANDOVER_INSPECTION" : "INTERNAL_INSPECTION";
                    var defectId = await defects.RecordAsync(item, source, id, resultId, d with
                    {
                        LocationArea = d.LocationArea ?? x.T.AreaCode,
                        PhotoDocumentIds = (d.PhotoDocumentIds ?? []).Concat(x.Photos).Distinct().ToList(),
                    }, x.T.DefaultCategoryCode, ct);
                    await ExecAsync("UPDATE hdo.InspectionResult SET DefectId = @defectId WHERE Id = @resultId;", new { defectId, resultId });
                }
            }
            await audit.WriteAsync("RESULTS", Entity, id, after: new { count = plan.Count, defects = plan.Count(x => x.Defect is not null) },
                legalEntityId: item.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    public async Task<InspectionDto> CompleteAsync(long id, InspectionActionRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(HandoverPermissions.InspectionPerform);
        var rv = Input.RowVersion(r.RowVersion);
        var current = await GetAsync(id, ct);
        if (current.Status != "IN_PROGRESS") throw new BusinessRuleException("INVALID_TRANSITION", "Lần kiểm tra đã kết thúc.");
        var missing = current.Results.Where(x => x.IsMandatory && x.Result is null or "NOT_CHECKED").Select(x => x.ItemCode).ToList();
        if (missing.Count > 0)
            throw new BusinessRuleException("HDO_INSPECTION_INCOMPLETE", $"Chưa kiểm tra hạng mục bắt buộc: {string.Join(", ", missing.Take(20))}.",
                new Dictionary<string, string[]> { ["items"] = missing.ToArray() });
        var blocking = await ScalarAsync<int>("""
            SELECT COUNT(*) FROM hdo.Defect WHERE InspectionId = @id AND BlocksHandover = 1 AND Status NOT IN ('CLOSED', 'CANCELLED') AND IsDeleted = 0;
            """, new { id });
        var outcome = blocking > 0 ? "FAIL" : current.Results.Any(x => x.Result == "FAIL") ? "PASS_WITH_DEFECTS" : "PASS";
        var note = Input.Optional(r.Note, "note", 2000) ?? current.Note;
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE hdo.Inspection SET Status = 'COMPLETED', Outcome = @outcome, CompletedAt = SYSUTCDATETIME(), Note = @note, UpdatedAt = SYSUTCDATETIME(),
                        UpdatedBy = @UserId
                    WHERE Id = @id AND Status = 'IN_PROGRESS' AND RowVersion = @rv;
                    """, new { outcome, note, me.UserId, id, rv }) == 0)
                throw new ConcurrencyConflictException();
            await audit.WriteAsync("COMPLETE", Entity, id, before: new { current.Status }, after: new { Status = "COMPLETED", outcome, blocking }, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    /// <summary>Cancels an inspection started by mistake (reason required); its results and defects stay as recorded.</summary>
    public async Task<InspectionDto> CancelAsync(long id, InspectionActionRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(HandoverPermissions.InspectionPerform);
        var rv = Input.RowVersion(r.RowVersion);
        var reason = Input.Reason(r.Reason);
        var (i, item) = await LoadAsync(id, HandoverPermissions.InspectionPerform, ct);
        if (i.Status != "IN_PROGRESS") throw new BusinessRuleException("INVALID_TRANSITION", "Lần kiểm tra đã kết thúc.");
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE hdo.Inspection SET Status = 'CANCELLED', CancelReason = @reason, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = 'IN_PROGRESS' AND RowVersion = @rv;
                    """, new { reason, me.UserId, id, rv }) == 0)
                throw new ConcurrencyConflictException();
            await audit.WriteAsync("CANCEL", Entity, id, before: new { i.Status }, after: new { Status = "CANCELLED", reason }, legalEntityId: item.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    private async Task<(Row Inspection, ItemRef Item)> LoadAsync(long id, string permission, CancellationToken ct)
    {
        var i = await FirstAsync<Row>("""
            SELECT Id, InspectionNo, ItemId, PropertyId, TemplateId, InspectionKind, InspectorUserId, CustomerPresent, StartedAt, CompletedAt, Outcome, Status,
                   Note, CancelReason, RowVersion
            FROM hdo.Inspection WHERE Id = @id AND IsDeleted = 0;
            """, new { id }) ?? throw new NotFoundException("Lần kiểm tra", id);
        return (i, await items.ItemRefAsync(i.ItemId, permission, ct));
    }

    private sealed record Row(long Id, string InspectionNo, long ItemId, long PropertyId, long TemplateId, string InspectionKind, long InspectorUserId,
        bool CustomerPresent, DateTime StartedAt, DateTime? CompletedAt, string? Outcome, string Status, string? Note, string? CancelReason, byte[] RowVersion);

    private sealed record StoredResult(long Id, long TemplateItemId, string Result, decimal? NumericValue, string? TextValue, string? Note, long CheckedBy,
        DateTime CheckedAt, long? DefectId, string? DefectNo);
}
