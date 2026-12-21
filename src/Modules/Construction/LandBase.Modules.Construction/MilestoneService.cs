using LandBase.Modules.Collection.Contracts;
using LandBase.Modules.Construction.Contracts;
using LandBase.Modules.Project.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;
using Microsoft.Data.SqlClient;

namespace LandBase.Modules.Construction;

/// <param name="CorrectsMilestoneId">LD-026: a correction milestone names the CONFIRMED milestone it corrects (a confirmed milestone is never revoked);
/// <paramref name="CorrectionReason"/> is then required. Set at creation only.</param>
public sealed record MilestoneInput(long? ProjectId, long? SubdivisionId, string? MilestoneCode, string? MilestoneName, DateOnly? PlannedDate, string? Note,
    string? RowVersion = null, long? CorrectsMilestoneId = null, string? CorrectionReason = null);
public sealed record MilestoneReport(string? RowVersion, DateOnly? ReachedDate, long? EvidenceDocumentId, string? Note);
public sealed record MilestoneAction(string? RowVersion, string? Reason = null);

public sealed record MilestoneDto(long Id, long LegalEntityId, long ProjectId, long? SubdivisionId, string MilestoneCode, string MilestoneName,
    DateOnly? PlannedDate, string Status, DateOnly? ReachedDate, long? EvidenceDocumentId, long? ReportedBy, DateTime? ReportedAt, long? ConfirmedBy,
    DateTime? ConfirmedAt, int InstallmentsDated, string? Note, string? StatusReason, long? CreatedBy, DateTime CreatedAt, string RowVersion,
    long? CorrectsMilestoneId, string? CorrectionReason, int UnitsUpdated);

/// <summary>
/// Construction milestones of M14 slice 1 (ADR-034). The site reports a milestone reached with the acceptance record (BQ-147); another person
/// confirms it (step-up). Confirmation dates the open MILESTONE installments with the same code on the project's (subdivision's) current contract
/// schedules – due on the confirmation business date, never earlier (BQ-148) – and publishes Milestone.Confirmed. A confirmed milestone is final:
/// there is no revoke (service and V124/V179 trigger); a mistake is corrected by a NEW milestone naming the confirmed one, with a reason, again
/// reported and confirmed by two people (LD-026). A correction dates no installment (an installment already due never moves back by itself).
/// LD-026: confirmation also moves the CONSTRUCTION status of the units its mappings cover (<see cref="MilestoneUnitStatusApplier"/>).
/// </summary>
public sealed class MilestoneService(IDbSession db, ICurrentUser me, IPermissionChecker permissions, IProjectAccess access, IProjectDirectory projects,
    IDocumentDirectory documents, IPaymentSchedules schedules, IOutbox outbox, IAuditLog audit, IClock clock, MilestoneUnitStatusApplier unitStatuses)
    : RepositoryBase(db)
{
    public const string Entity = "ops.Milestone";

    public async Task<MilestoneDto> CreateAsync(MilestoneInput r, CancellationToken ct = default)
    {
        permissions.Ensure(ConstructionPermissions.MilestoneManage);
        var projectId = Input.Required(r.ProjectId, "projectId");
        var project = await projects.GetProjectAsync(projectId, ct);
        if (project is null || !(await access.ForPermissionAsync(ConstructionPermissions.MilestoneManage, ct)).Allows(projectId)) throw new NotFoundException("Dự án", projectId);
        var v = await ValidateAsync(projectId, r, ct);
        string? correctionReason = null;
        if (r.CorrectsMilestoneId is { } cid)
        {
            var corrected = await FirstAsync<MilestoneDto>(Select + " WHERE m.Id = @cid AND m.IsDeleted = 0;", new { cid });
            if (corrected is null || corrected.ProjectId != projectId) throw ValidationException.For("correctsMilestoneId", "Mốc được điều chỉnh không thuộc dự án.");
            if (corrected.Status != "CONFIRMED")
                throw new BusinessRuleException("OPS_CORRECTION_TARGET", "Chỉ lập mốc điều chỉnh cho mốc đã xác nhận; mốc chưa xác nhận thì trả lại hoặc hủy.");
            correctionReason = Input.Reason(r.CorrectionReason, "correctionReason");
        }
        var id = await Db.InTransactionAsync(async () =>
        {
            long newId;
            try
            {
                newId = await ScalarAsync<long>("""
                    INSERT INTO ops.Milestone (TenantId, LegalEntityId, ProjectId, SubdivisionId, MilestoneCode, MilestoneName, PlannedDate, Note, Status,
                        CorrectsMilestoneId, CorrectionReason, CreatedBy)
                    VALUES (@TenantId, @LegalEntityId, @projectId, @SubdivisionId, @Code, @Name, @PlannedDate, @Note, 'PLANNED', @CorrectsMilestoneId,
                        @correctionReason, @UserId);
                    SELECT CAST(SCOPE_IDENTITY() AS bigint);
                    """, new { me.TenantId, project.LegalEntityId, projectId, r.SubdivisionId, v.Code, v.Name, r.PlannedDate, v.Note, r.CorrectsMilestoneId,
                    correctionReason, me.UserId });
            }
            catch (SqlException e) when (e.Number is 2601 or 2627)
            {
                throw new ConflictException($"Mốc {v.Code} đã có cho phạm vi này.", "OPS_MILESTONE_EXISTS");
            }
            await audit.WriteAsync(r.CorrectsMilestoneId is null ? "CREATE" : "CREATE_CORRECTION", Entity, newId,
                after: new { projectId, r.SubdivisionId, v.Code, v.Name, r.PlannedDate, r.CorrectsMilestoneId, correctionReason }, legalEntityId: project.LegalEntityId, ct: ct);
            return newId;
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    public async Task<MilestoneDto> UpdateAsync(long id, MilestoneInput r, CancellationToken ct = default)
    {
        var rv = RowVersion(r.RowVersion);
        var m = await LoadAsync(id, ConstructionPermissions.MilestoneManage, ct);
        if (m.Status != "PLANNED") throw new BusinessRuleException("OPS_MILESTONE_LOCKED", "Chỉ sửa mốc đang kế hoạch.");
        var v = await ValidateAsync(m.ProjectId, r, ct);
        await Db.InTransactionAsync(async () =>
        {
            try
            {
                if (await ExecAsync("""
                        UPDATE ops.Milestone SET SubdivisionId = @SubdivisionId, MilestoneCode = @Code, MilestoneName = @Name, PlannedDate = @PlannedDate, Note = @Note,
                            UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                        WHERE Id = @id AND Status = 'PLANNED' AND CAST(RowVersion AS bigint) = @rv;
                        """, new { r.SubdivisionId, v.Code, v.Name, r.PlannedDate, v.Note, me.UserId, id, rv }) == 0)
                    throw new ConcurrencyConflictException();
            }
            catch (SqlException e) when (e.Number is 2601 or 2627)
            {
                throw new ConflictException($"Mốc {v.Code} đã có cho phạm vi này.", "OPS_MILESTONE_EXISTS");
            }
            await audit.WriteAsync("UPDATE", Entity, id, before: new { m.MilestoneCode, m.MilestoneName, m.PlannedDate, m.SubdivisionId },
                after: new { v.Code, v.Name, r.PlannedDate, r.SubdivisionId }, legalEntityId: m.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    /// <summary>PLANNED → REPORTED: reached date (not in the future) and the acceptance record (a document of the same legal entity).</summary>
    public async Task<MilestoneDto> ReportAsync(long id, MilestoneReport r, CancellationToken ct = default)
    {
        var rv = RowVersion(r.RowVersion);
        var m = await LoadAsync(id, ConstructionPermissions.MilestoneReport, ct);
        if (m.Status != "PLANNED") throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ báo cáo mốc đang kế hoạch.");
        var reached = Input.Required(r.ReachedDate, "reachedDate");
        if (reached > clock.BusinessToday) throw ValidationException.For("reachedDate", "Ngày đạt không ở tương lai.");
        var docId = Input.Required(r.EvidenceDocumentId, "evidenceDocumentId");
        var doc = await documents.GetAsync(docId, ct);
        if (doc is null || doc.LegalEntityId != m.LegalEntityId) throw new BusinessRuleException("OPS_EVIDENCE_INVALID", "Biên bản phải là tài liệu của pháp nhân dự án.");
        var note = Input.Optional(r.Note, "note", 1000) ?? m.Note;
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE ops.Milestone SET Status = 'REPORTED', ReachedDate = @reached, EvidenceDocumentId = @docId, ReportedBy = @UserId, ReportedAt = SYSUTCDATETIME(),
                        Note = @note, StatusReason = NULL, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = 'PLANNED' AND CAST(RowVersion AS bigint) = @rv;
                    """, new { reached, docId, note, me.UserId, id, rv }) == 0)
                throw new ConcurrencyConflictException();
            await audit.WriteAsync("REPORT", Entity, id, before: new { m.Status }, after: new { Status = "REPORTED", reached, docId }, legalEntityId: m.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    /// <summary>REPORTED → CONFIRMED by someone other than the reporter (step-up); dates the MILESTONE installments on the confirmation business date
    /// (not for a correction) and moves the mapped units' CONSTRUCTION status (LD-026), all in one transaction.</summary>
    public async Task<MilestoneDto> ConfirmAsync(long id, MilestoneAction r, CancellationToken ct = default)
    {
        var rv = RowVersion(r.RowVersion);
        var m = await LoadAsync(id, ConstructionPermissions.MilestoneConfirm, ct);
        if (m.Status != "REPORTED") throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ xác nhận mốc đã báo cáo.");
        if (m.ReportedBy == me.UserId) throw new BusinessRuleException("OPS_SELF_CONFIRM", "Người báo cáo không tự xác nhận mốc.");
        var today = clock.BusinessToday;
        await Db.InTransactionAsync(async () =>
        {
            var dated = m.CorrectsMilestoneId is null ? await schedules.SetMilestoneDueDatesAsync(m.ProjectId, m.SubdivisionId, m.MilestoneCode, today, ct) : 0;
            var units = await unitStatuses.ApplyAsync(id, m.ProjectId, m.SubdivisionId, m.MilestoneCode, ct);
            if (await ExecAsync("""
                    UPDATE ops.Milestone SET Status = 'CONFIRMED', ConfirmedBy = @UserId, ConfirmedAt = SYSUTCDATETIME(), InstallmentsDated = @dated,
                        UnitsUpdated = @units, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = 'REPORTED' AND CAST(RowVersion AS bigint) = @rv;
                    """, new { me.UserId, dated, units, id, rv }) == 0)
                throw new ConcurrencyConflictException();
            await outbox.EnqueueAsync(new MilestoneConfirmed(me.TenantId, m.LegalEntityId, id, m.ProjectId, m.SubdivisionId, m.MilestoneCode, m.ReachedDate!.Value,
                today, dated, clock.UtcNow), ct);
            await audit.WriteAsync("CONFIRM", Entity, id, before: new { m.Status }, after: new { Status = "CONFIRMED", dueDate = today, dated, units }, legalEntityId: m.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    /// <summary>REPORTED → PLANNED with a reason (record insufficient, date wrong); the report data is cleared.</summary>
    public async Task<MilestoneDto> SendBackAsync(long id, MilestoneAction r, CancellationToken ct = default)
    {
        var rv = RowVersion(r.RowVersion);
        var reason = Input.Reason(r.Reason);
        var m = await LoadAsync(id, ConstructionPermissions.MilestoneConfirm, ct);
        if (m.Status != "REPORTED") throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ trả lại mốc đã báo cáo.");
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE ops.Milestone SET Status = 'PLANNED', ReachedDate = NULL, EvidenceDocumentId = NULL, ReportedBy = NULL, ReportedAt = NULL,
                        StatusReason = @reason, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = 'REPORTED' AND CAST(RowVersion AS bigint) = @rv;
                    """, new { reason, me.UserId, id, rv }) == 0)
                throw new ConcurrencyConflictException();
            await audit.WriteAsync("SEND_BACK", Entity, id, before: new { m.Status, m.ReachedDate, m.EvidenceDocumentId }, after: new { Status = "PLANNED", reason },
                legalEntityId: m.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    public async Task<MilestoneDto> CancelAsync(long id, MilestoneAction r, CancellationToken ct = default)
    {
        var rv = RowVersion(r.RowVersion);
        var reason = Input.Reason(r.Reason);
        var m = await LoadAsync(id, ConstructionPermissions.MilestoneManage, ct);
        if (m.Status != "PLANNED") throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ hủy mốc đang kế hoạch.");
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE ops.Milestone SET Status = 'CANCELLED', StatusReason = @reason, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = 'PLANNED' AND CAST(RowVersion AS bigint) = @rv;
                    """, new { reason, me.UserId, id, rv }) == 0)
                throw new ConcurrencyConflictException();
            await audit.WriteAsync("CANCEL", Entity, id, before: new { m.Status }, after: new { Status = "CANCELLED", reason }, legalEntityId: m.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    public Task<MilestoneDto> GetAsync(long id, CancellationToken ct = default) => LoadAsync(id, ConstructionPermissions.MilestoneView, ct);

    public async Task<IReadOnlyList<MilestoneDto>> ListAsync(long? projectId, string? status, CancellationToken ct = default)
    {
        permissions.Ensure(ConstructionPermissions.MilestoneView);
        var scope = await access.ForPermissionAsync(ConstructionPermissions.MilestoneView, ct);
        return (await QueryAsync<MilestoneDto>(Select + "\n" + """
             WHERE m.IsDeleted = 0 AND (@all = 1 OR m.ProjectId IN @projectIds) AND (@projectId IS NULL OR m.ProjectId = @projectId)
               AND (@status IS NULL OR m.Status = @status)
             ORDER BY m.ProjectId, ISNULL(m.PlannedDate, '99991231'), m.MilestoneCode;
             """, new { all = scope.All, projectIds = scope.ProjectIds.DefaultIfEmpty(-1).ToArray(), projectId,
            status = string.IsNullOrWhiteSpace(status) ? null : status.Trim().ToUpperInvariant() })).ToList();
    }

    private const string Select = """
        SELECT m.Id, m.LegalEntityId, m.ProjectId, m.SubdivisionId, m.MilestoneCode, m.MilestoneName, m.PlannedDate, m.Status, m.ReachedDate, m.EvidenceDocumentId,
               m.ReportedBy, m.ReportedAt, m.ConfirmedBy, m.ConfirmedAt, m.InstallmentsDated, m.Note, m.StatusReason, m.CreatedBy, m.CreatedAt,
               CONVERT(varchar(20), CAST(m.RowVersion AS bigint)) AS RowVersion, m.CorrectsMilestoneId, m.CorrectionReason, m.UnitsUpdated
        FROM ops.Milestone m
        """;

    private async Task<MilestoneDto> LoadAsync(long id, string permission, CancellationToken ct)
    {
        permissions.Ensure(permission);
        var m = await FirstAsync<MilestoneDto>(Select + " WHERE m.Id = @id AND m.IsDeleted = 0;", new { id });
        if (m is null || !(await access.ForPermissionAsync(permission, ct)).Allows(m.ProjectId)) throw new NotFoundException("Mốc tiến độ", id);
        return m;
    }

    private async Task<(string Code, string Name, string? Note)> ValidateAsync(long projectId, MilestoneInput r, CancellationToken ct)
    {
        var v = (Input.Code(r.MilestoneCode, "milestoneCode"), Input.Text(r.MilestoneName, "milestoneName", 200), Input.Optional(r.Note, "note", 1000));
        if (r.SubdivisionId is { } sid && (await projects.GetSubdivisionAsync(sid, ct))?.ProjectId != projectId)
            throw ValidationException.For("subdivisionId", "Phân khu không thuộc dự án.");
        return v;
    }

    internal static long RowVersion(string? value) =>
        long.TryParse(value, out var v) ? v : string.IsNullOrWhiteSpace(value) ? throw new RowVersionRequiredException()
            : throw ValidationException.For("rowVersion", "rowVersion không hợp lệ.");
}

/// <summary>Milestone names by code (ADR-089). RLS applies.</summary>
public sealed class MilestoneDirectory(IDbSession db) : RepositoryBase(db), IMilestoneDirectory
{
    public async Task<IReadOnlyDictionary<string, string>> NamesAsync(long projectId, IReadOnlyCollection<string> codes, CancellationToken ct = default)
    {
        if (codes.Count == 0) return new Dictionary<string, string>();
        var rows = await QueryAsync<(string MilestoneCode, string MilestoneName)>("""
            SELECT MilestoneCode, MilestoneName FROM ops.Milestone
            WHERE ProjectId = @projectId AND MilestoneCode IN @codes AND IsDeleted = 0 AND Status <> 'CANCELLED'
            ORDER BY CASE WHEN SubdivisionId IS NULL THEN 0 ELSE 1 END, Id;
            """, new { projectId, codes = codes.Distinct().ToArray() });
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var r in rows) names.TryAdd(r.MilestoneCode, r.MilestoneName);
        return names;
    }
}
