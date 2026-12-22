using LandBase.Modules.Land.Contracts;
using LandBase.Modules.Project.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Modules.Land;

public sealed record CaseInput(long? LegalEntityId, string? Title, long? ProjectId, decimal? TotalInvestment, decimal? ExpectedRevenue, decimal? ExpectedProfit,
    decimal? IrrPct, short? PaybackMonths, string? Assumptions, long? FeasibilityDocumentId, IReadOnlyList<long>? ParcelIds, string? RowVersion = null);
public sealed record CaseAction(string? RowVersion, string? Reason = null);
/// <summary>A02 / ADR-113: link an approved case to the project it led to (once, when the case has no project yet).</summary>
public sealed record CaseLinkProject(long? ProjectId, string? RowVersion);
public sealed record CaseParcelDto(long ParcelId, string ParcelCode, string ParcelName, decimal AreaM2, string LegalStatus);
public sealed record CaseDto(long Id, long LegalEntityId, string CaseNo, string Title, long? ProjectId, decimal TotalInvestment, decimal ExpectedRevenue,
    decimal ExpectedProfit, decimal? IrrPct, short? PaybackMonths, string? Assumptions, long? FeasibilityDocumentId, string Status, long? CreatedBy,
    DateTime CreatedAt, long? SubmittedBy, DateTime? SubmittedAt, long? ApprovedBy, DateTime? ApprovedAt, string? StatusReason, string RowVersion,
    IReadOnlyList<CaseParcelDto> Parcels);

/// <summary>
/// Investment cases of M03 slice 1 (ADR-035). Figures are typed from the feasibility study – the system does not compute IRR or profit (BQ-151);
/// a case needs at least one parcel and the feasibility document to be submitted; workflow INVESTMENT_CASE (amount = total investment) approves
/// it, never its author. Parcels still UNVERIFIED or DISPUTED are shown, not blocked (BQ-152).
/// </summary>
public sealed class InvestmentService(IDbSession db, ICurrentUser me, IPermissionChecker permissions, IProjectDirectory projects, IDocumentDirectory documents,
    IWorkflowEngine workflow, IAuditLog audit, IClock clock, Analytics.InvestmentAnalyticsService analytics) : RepositoryBase(db)
{
    public const string Entity = "ivm.InvestmentCase";

    public async Task<CaseDto> CreateAsync(CaseInput r, CancellationToken ct = default)
    {
        permissions.Ensure(LandPermissions.CaseManage);
        var le = r.LegalEntityId is { } x
            ? me.LegalEntityIds.Contains(x) ? x : throw new AccessDeniedException("LEGAL_ENTITY_FORBIDDEN", "Pháp nhân không thuộc ngữ cảnh làm việc.")
            : me.LegalEntityIds.Count == 1 ? me.LegalEntityIds[0] : throw ValidationException.For("legalEntityId", "Chọn pháp nhân.");
        var v = await ValidateAsync(le, r, ct);
        var id = await Db.InTransactionAsync(async () =>
        {
            var no = $"PADT{clock.BusinessToday:yyMM}-{await ScalarAsync<long>("SELECT NEXT VALUE FOR ivm.DocNo;"):D4}";
            var newId = await ScalarAsync<long>("""
                INSERT INTO ivm.InvestmentCase (TenantId, LegalEntityId, CaseNo, Title, ProjectId, TotalInvestment, ExpectedRevenue, ExpectedProfit, IrrPct,
                    PaybackMonths, Assumptions, FeasibilityDocumentId, Status, CreatedBy)
                VALUES (@TenantId, @le, @no, @Title, @ProjectId, @Total, @Revenue, @Profit, @Irr, @PaybackMonths, @Assumptions, @FeasibilityDocumentId, 'DRAFT', @UserId);
                SELECT CAST(SCOPE_IDENTITY() AS bigint);
                """, new { me.TenantId, le, no, v.Title, r.ProjectId, v.Total, v.Revenue, v.Profit, v.Irr, r.PaybackMonths, v.Assumptions, r.FeasibilityDocumentId, me.UserId });
            await LinkAsync(newId, v.Parcels);
            await audit.WriteAsync("CREATE", Entity, newId, after: new { no, v.Title, v.Total, v.Revenue, v.Profit, v.Irr, parcels = v.Parcels }, legalEntityId: le, ct: ct);
            return newId;
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    public async Task<CaseDto> UpdateAsync(long id, CaseInput r, CancellationToken ct = default)
    {
        permissions.Ensure(LandPermissions.CaseManage);
        var rv = ParcelService.RowVersion(r.RowVersion);
        var c = await GetAsync(id, ct);
        if (c.Status != "DRAFT") throw new BusinessRuleException("IVM_CASE_LOCKED", "Chỉ sửa phương án nháp.");
        var v = await ValidateAsync(c.LegalEntityId, r, ct);
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE ivm.InvestmentCase SET Title = @Title, ProjectId = @ProjectId, TotalInvestment = @Total, ExpectedRevenue = @Revenue, ExpectedProfit = @Profit,
                        IrrPct = @Irr, PaybackMonths = @PaybackMonths, Assumptions = @Assumptions, FeasibilityDocumentId = @FeasibilityDocumentId,
                        UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = 'DRAFT' AND CAST(RowVersion AS bigint) = @rv;
                    """, new { v.Title, r.ProjectId, v.Total, v.Revenue, v.Profit, v.Irr, r.PaybackMonths, v.Assumptions, r.FeasibilityDocumentId, me.UserId, id, rv }) == 0)
                throw new ConcurrencyConflictException();
            await ExecAsync("DELETE FROM ivm.CaseParcel WHERE CaseId = @id;", new { id });
            await LinkAsync(id, v.Parcels);
            await audit.WriteAsync("UPDATE", Entity, id, before: new { c.TotalInvestment, c.ExpectedRevenue, c.ExpectedProfit, c.IrrPct },
                after: new { v.Total, v.Revenue, v.Profit, v.Irr, parcels = v.Parcels }, legalEntityId: c.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    public async Task<CaseDto> SubmitAsync(long id, CaseAction r, CancellationToken ct = default)
    {
        permissions.Ensure(LandPermissions.CaseManage);
        var rv = ParcelService.RowVersion(r.RowVersion);
        var c = await GetAsync(id, ct);
        if (c.Status != "DRAFT") throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ trình phương án nháp.");
        if (c.Parcels.Count == 0 || c.FeasibilityDocumentId is null)
            throw new BusinessRuleException("IVM_CASE_INCOMPLETE", "Cần ít nhất một thửa đất và báo cáo khả thi đính kèm.");
        await analytics.EnsureCurrentSnapshotAsync(id);   // ADR-102: a schedule is submitted with the results of its current revision
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE ivm.InvestmentCase SET Status = 'PENDING_APPROVAL', SubmittedBy = @UserId, SubmittedAt = SYSUTCDATETIME(), StatusReason = NULL,
                        UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = 'DRAFT' AND CAST(RowVersion AS bigint) = @rv;
                    """, new { me.UserId, id, rv }) == 0)
                throw new ConcurrencyConflictException();
            await workflow.SubmitAsync(new WorkflowSubmission(CaseWorkflowHandler.Type, id, $"Phương án đầu tư {c.CaseNo} – {c.Title}", c.CaseNo, c.TotalInvestment,
                c.LegalEntityId, CaseWorkflowHandler.Standard, new[] { c.CreatedBy ?? me.UserId, me.UserId }.Distinct().ToList()), ct);
            await audit.WriteAsync("SUBMIT", Entity, id, before: new { c.Status }, after: new { Status = "PENDING_APPROVAL" }, legalEntityId: c.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    public async Task<CaseDto> CancelAsync(long id, CaseAction r, CancellationToken ct = default)
    {
        permissions.Ensure(LandPermissions.CaseManage);
        var rv = ParcelService.RowVersion(r.RowVersion);
        var reason = Input.Reason(r.Reason);
        var c = await GetAsync(id, ct);
        if (c.Status is not ("DRAFT" or "PENDING_APPROVAL")) throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ hủy phương án nháp hoặc chờ duyệt.");
        await Db.InTransactionAsync(async () =>
        {
            if (c.Status == "PENDING_APPROVAL") await workflow.WithdrawAsync(CaseWorkflowHandler.Type, id, reason, ct);
            if (await ExecAsync("""
                    UPDATE ivm.InvestmentCase SET Status = 'CANCELLED', StatusReason = @reason, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = @Status AND CAST(RowVersion AS bigint) = @rv;
                    """, new { reason, me.UserId, id, c.Status, rv }) == 0)
                throw new ConcurrencyConflictException();
            await audit.WriteAsync("CANCEL", Entity, id, before: new { c.Status }, after: new { Status = "CANCELLED", reason }, legalEntityId: c.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    /// <summary>
    /// A02 / ADR-113 – lifecycle link land → investment case → project: a case is often approved before the project record exists. The approved
    /// case is linked once to a project of the same legal entity (not cancelled); its figures stay frozen (V166 trigger allows only this change).
    /// </summary>
    public async Task<CaseDto> LinkProjectAsync(long id, CaseLinkProject r, CancellationToken ct = default)
    {
        permissions.Ensure(LandPermissions.CaseManage);
        var rv = ParcelService.RowVersion(r.RowVersion);
        var projectId = r.ProjectId ?? throw ValidationException.For("projectId", "Chọn dự án.");
        var c = await GetAsync(id, ct);
        if (c.Status != "APPROVED") throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ gắn dự án cho phương án đã duyệt (phương án nháp: sửa trực tiếp).");
        if (c.ProjectId is not null) throw new BusinessRuleException("IVM_CASE_PROJECT_LINKED", "Phương án đã gắn với một dự án.");
        var project = await projects.GetProjectAsync(projectId, ct);
        if (project is null || project.LegalEntityId != c.LegalEntityId)
            throw new BusinessRuleException("IVM_PROJECT_INVALID", "Dự án không thuộc pháp nhân của phương án.");
        if (project.Status == "CANCELLED") throw new BusinessRuleException("IVM_PROJECT_INVALID", "Dự án đã hủy.");
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE ivm.InvestmentCase SET ProjectId = @projectId, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = 'APPROVED' AND ProjectId IS NULL AND CAST(RowVersion AS bigint) = @rv;
                    """, new { projectId, me.UserId, id, rv }) == 0)
                throw new ConcurrencyConflictException();
            await audit.WriteAsync("LINK_PROJECT", Entity, id, before: new { ProjectId = (long?)null }, after: new { ProjectId = projectId, project.ProjectCode },
                legalEntityId: c.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    public async Task<CaseDto> GetAsync(long id, CancellationToken ct = default)
    {
        permissions.Ensure(LandPermissions.CaseView);
        var c = await FirstAsync<Row>(Select + " WHERE c.Id = @id AND c.IsDeleted = 0;", new { id }) ?? throw new NotFoundException("Phương án đầu tư", id);
        var parcels = (await QueryAsync<CaseParcelDto>("""
            SELECT p.Id AS ParcelId, p.ParcelCode, p.ParcelName, p.AreaM2, p.LegalStatus FROM ivm.CaseParcel cp JOIN land.Parcel p ON p.Id = cp.ParcelId
            WHERE cp.CaseId = @id ORDER BY p.ParcelCode;
            """, new { id })).ToList();
        return c.ToDto(parcels);
    }

    /// <summary>Cases, optionally of one status and / or one project (A02: the project page asks for its own cases).</summary>
    public async Task<IReadOnlyList<CaseDto>> ListAsync(string? status, CancellationToken ct = default, long? projectId = null)
    {
        permissions.Ensure(LandPermissions.CaseView);
        return (await QueryAsync<Row>(Select + " WHERE c.IsDeleted = 0 AND (@status IS NULL OR c.Status = @status) AND (@projectId IS NULL OR c.ProjectId = @projectId) ORDER BY c.Id DESC;",
            new { status = string.IsNullOrWhiteSpace(status) ? null : status.Trim().ToUpperInvariant(), projectId })).Select(x => x.ToDto([])).ToList();
    }

    private const string Select = """
        SELECT c.Id, c.LegalEntityId, c.CaseNo, c.Title, c.ProjectId, c.TotalInvestment, c.ExpectedRevenue, c.ExpectedProfit, c.IrrPct, c.PaybackMonths, c.Assumptions,
               c.FeasibilityDocumentId, c.Status, c.CreatedBy, c.CreatedAt, c.SubmittedBy, c.SubmittedAt, c.ApprovedBy, c.ApprovedAt, c.StatusReason,
               CONVERT(varchar(20), CAST(c.RowVersion AS bigint)) AS RowVersion
        FROM ivm.InvestmentCase c
        """;

    private sealed record Row(long Id, long LegalEntityId, string CaseNo, string Title, long? ProjectId, decimal TotalInvestment, decimal ExpectedRevenue,
        decimal ExpectedProfit, decimal? IrrPct, short? PaybackMonths, string? Assumptions, long? FeasibilityDocumentId, string Status, long? CreatedBy,
        DateTime CreatedAt, long? SubmittedBy, DateTime? SubmittedAt, long? ApprovedBy, DateTime? ApprovedAt, string? StatusReason, string RowVersion)
    {
        public CaseDto ToDto(IReadOnlyList<CaseParcelDto> p) => new(Id, LegalEntityId, CaseNo, Title, ProjectId, TotalInvestment, ExpectedRevenue, ExpectedProfit,
            IrrPct, PaybackMonths, Assumptions, FeasibilityDocumentId, Status, CreatedBy, CreatedAt, SubmittedBy, SubmittedAt, ApprovedBy, ApprovedAt, StatusReason,
            RowVersion, p);
    }

    private sealed record Valid(string Title, decimal Total, decimal Revenue, decimal Profit, decimal? Irr, string? Assumptions, IReadOnlyList<long> Parcels);

    private async Task<Valid> ValidateAsync(long le, CaseInput r, CancellationToken ct)
    {
        var total = Math.Round(Input.Required(r.TotalInvestment, "totalInvestment"), 0);
        if (total <= 0) throw ValidationException.For("totalInvestment", "Tổng mức đầu tư phải > 0.");
        var revenue = Math.Round(Input.Required(r.ExpectedRevenue, "expectedRevenue"), 0);
        if (revenue < 0) throw ValidationException.For("expectedRevenue", "Doanh thu không âm.");
        var profit = Math.Round(Input.Required(r.ExpectedProfit, "expectedProfit"), 0);
        if (r.IrrPct is < -100 or > 1000) throw ValidationException.For("irrPct", "IRR trong khoảng -100% đến 1000%.");
        if (r.PaybackMonths is <= 0) throw ValidationException.For("paybackMonths", "Thời gian hoàn vốn phải > 0.");
        if (r.ProjectId is { } pid && (await projects.GetProjectAsync(pid, ct))?.LegalEntityId != le)
            throw new BusinessRuleException("IVM_PROJECT_INVALID", "Dự án không thuộc pháp nhân của phương án.");
        if (r.FeasibilityDocumentId is { } did && (await documents.GetAsync(did, ct))?.LegalEntityId != le)
            throw new BusinessRuleException("IVM_DOCUMENT_INVALID", "Báo cáo khả thi phải là tài liệu của pháp nhân.");
        var parcels = (r.ParcelIds ?? []).Distinct().ToList();
        if (parcels.Count > 200) throw ValidationException.For("parcelIds", "Tối đa 200 thửa.");
        if (parcels.Count > 0 && await ScalarAsync<int>("SELECT COUNT(*) FROM land.Parcel WHERE Id IN @parcels AND LegalEntityId = @le AND IsDeleted = 0;",
                new { parcels, le }) != parcels.Count)
            throw new BusinessRuleException("IVM_PARCEL_INVALID", "Thửa đất không thuộc pháp nhân của phương án.");
        return new Valid(Input.Text(r.Title, "title", 255), total, revenue, profit, r.IrrPct is { } irr ? Math.Round(irr, 2) : null,
            Input.Optional(r.Assumptions, "assumptions", 4000), parcels);
    }

    private async Task LinkAsync(long caseId, IReadOnlyList<long> parcels)
    {
        foreach (var parcelId in parcels)
            await ExecAsync("INSERT INTO ivm.CaseParcel (TenantId, CaseId, ParcelId, CreatedBy) VALUES (@TenantId, @caseId, @parcelId, @UserId);",
                new { me.TenantId, caseId, parcelId, me.UserId });
    }
}

/// <summary>Approval of an investment case (workflow INVESTMENT_CASE): approved → APPROVED, never by its author; rejected / returned / withdrawn → DRAFT.</summary>
public sealed class CaseWorkflowHandler(IDbSession db, IAuditLog audit, IClock clock) : RepositoryBase(db), IWorkflowDocumentHandler
{
    public const string Type = "INVESTMENT_CASE";
    public const string Standard = "STANDARD";

    public static WorkflowDocumentType Registration => new(Type, "Duyệt phương án đầu tư", LandModule.Code, LandPermissions.CaseApprove, [Standard]);

    public string DocumentType => Type;

    public async Task OnApprovedAsync(WorkflowOutcome o, CancellationToken ct)
    {
        var c = await LoadAsync(o.DocumentId);
        var self = WorkflowSelfApproval.Check(o, "Người lập phương án không tự duyệt.", c.CreatedBy);   // ADR-129
        // ADR-102: the snapshot of the current cash-flow revision is frozen with the approval (submission required it when a schedule exists).
        var snapshotId = await FirstAsync<long?>("""
            SELECT TOP (1) s.Id FROM ivm.AnalyticsSnapshot s JOIN ivm.InvestmentCase c ON c.Id = s.CaseId AND s.Revision = c.CashFlowRevision
            WHERE s.CaseId = @Id ORDER BY s.Id DESC;
            """, new { c.Id });
        if (snapshotId is { } sid)
        {
            await ExecAsync("UPDATE ivm.AnalyticsSnapshot SET IsFrozen = 1, FrozenAt = @now, FrozenBy = @ActorUserId, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @ActorUserId WHERE Id = @sid AND IsFrozen = 0;",
                new { now = clock.UtcNow, o.ActorUserId, sid });
            await ExecAsync("UPDATE ivm.InvestmentCase SET ApprovedSnapshotId = @sid WHERE Id = @Id AND Status = 'PENDING_APPROVAL';", new { sid, c.Id });
        }
        await SetAsync(o, c, "APPROVED", "APPROVE", true, ct, self);
    }

    public async Task OnRejectedAsync(WorkflowOutcome o, CancellationToken ct) => await SetAsync(o, await LoadAsync(o.DocumentId), "DRAFT", "REJECT", false, ct);
    public async Task OnReturnedAsync(WorkflowOutcome o, CancellationToken ct) => await SetAsync(o, await LoadAsync(o.DocumentId), "DRAFT", "RETURN", false, ct);
    public async Task OnCancelledAsync(WorkflowOutcome o, CancellationToken ct) => await SetAsync(o, await LoadAsync(o.DocumentId), "DRAFT", "WITHDRAW", false, ct);

    private async Task<(long Id, long LegalEntityId, string Status, long? CreatedBy)> LoadAsync(long id)
    {
        var c = await FirstAsync<(long Id, long LegalEntityId, string Status, long? CreatedBy)>(
            "SELECT Id, LegalEntityId, Status, CreatedBy FROM ivm.InvestmentCase WITH (UPDLOCK, ROWLOCK) WHERE Id = @id AND IsDeleted = 0;", new { id });
        if (c == default) throw new NotFoundException("Phương án đầu tư", id);
        if (c.Status != "PENDING_APPROVAL") throw new BusinessRuleException("INVALID_TRANSITION", "Phương án không ở trạng thái chờ duyệt.");
        return c;
    }

    private async Task SetAsync(WorkflowOutcome o, (long Id, long LegalEntityId, string Status, long? CreatedBy) c, string to, string action, bool approve,
        CancellationToken ct, bool self = false)
    {
        await ExecAsync("""
            UPDATE ivm.InvestmentCase SET Status = @to, ApprovedBy = CASE WHEN @approve = 1 THEN @ActorUserId END, SelfApproved = CASE WHEN @approve = 1 AND @self = 1 THEN 1 ELSE 0 END,
                ApprovedAt = CASE WHEN @approve = 1 THEN @now END, StatusReason = CASE WHEN @approve = 1 THEN NULL ELSE @Comment END,
                UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @ActorUserId
            WHERE Id = @Id AND Status = 'PENDING_APPROVAL';
            """, new { to, approve, self, o.ActorUserId, now = clock.UtcNow, o.Comment, c.Id });
        await audit.WriteAsync(action, InvestmentService.Entity, c.Id, before: new { c.Status }, after: new { Status = to, o.Comment, WorkflowInstanceId = o.InstanceId },
            legalEntityId: c.LegalEntityId, ct: ct);
    }
}
