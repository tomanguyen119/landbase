using System.Text.Json;
using LandBase.Modules.Agency.Contracts;
using LandBase.Modules.Project.Contracts;
using LandBase.Modules.Property.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;
using Microsoft.Data.SqlClient;

namespace LandBase.Modules.Agency;

public sealed record AgencyContractRequest(long? PartnerId, long? ProjectId, DateOnly? ValidFrom, DateOnly? ValidTo, long? SignedDocumentId,
    JsonElement? CommissionTerms, short? MaxActiveHolds, string? Note, string? RowVersion = null);
public sealed record ContractActionRequest(string? RowVersion, string? Reason = null);
public sealed record AllocationRequest(long? PropertyId, long? SubdivisionId, bool? IsExclusive, DateOnly? ValidFrom, DateOnly? ValidTo);
public sealed record RevokeRequest(string? Reason);

public sealed record AllocationDto(long Id, long? SubdivisionId, string? SubdivisionCode, long? PropertyId, string? PropertyCode, bool IsExclusive,
    DateOnly ValidFrom, DateOnly? ValidTo, string Status, long? RevokedBy, DateTime? RevokedAt, string? RevokeReason, long? CreatedBy, DateTime CreatedAt);
public sealed record AgencyContractDto(long Id, string ContractNo, long LegalEntityId, long PartnerId, string PartnerCode, string PartnerName, long ProjectId,
    DateOnly ValidFrom, DateOnly ValidTo, long? SignedDocumentId, string CommissionTermsJson, short? MaxActiveHolds, string? Note, string Status,
    long? SubmittedBy, DateTime? SubmittedAt, long? ApprovedBy, DateTime? ApprovedAt, string? StatusReason, long? CreatedBy, DateTime CreatedAt,
    string RowVersion, IReadOnlyList<AllocationDto> Allocations);

/// <summary>
/// Distribution contracts and allocations of M10 (ADR-024). A contract of one partner for one project is drafted with the commission terms copied
/// from the signed contract (recorded, not computed – BQ-33), submitted to workflow AGENCY_CONTRACT and approved by someone other than its author.
/// Units or subdivisions are allocated to it; an exclusive allocation keeps every other contract off the unit (trigger 51122).
/// </summary>
public sealed class DistributionService(IDbSession db, ICurrentUser me, IPermissionChecker permissions, IProjectAccess access, IProjectDirectory projects,
    IPropertySalesDirectory properties, IDocumentDirectory documents, IWorkflowEngine workflow, IAuditLog audit, IClock clock) : RepositoryBase(db)
{
    public const string Entity = "agy.AgencyContract";
    public static readonly string[] Statuses = ["DRAFT", "PENDING_APPROVAL", "ACTIVE", "SUSPENDED", "EXPIRED", "TERMINATED", "CANCELLED"];
    private static readonly string[] Bases = ["NET_EX_VAT", "LIST_EX_VAT", "NET_INC_VAT", "OTHER"];

    public async Task<AgencyContractDto> CreateAsync(AgencyContractRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(AgencyPermissions.ContractManage);
        var projectId = Input.Required(r.ProjectId, "projectId");
        var project = await projects.GetProjectAsync(projectId, ct);
        if (project is null || !(await access.ForPermissionAsync(AgencyPermissions.ContractManage, ct)).Allows(projectId))
            throw new NotFoundException("Dự án", projectId);
        var partnerId = Input.Required(r.PartnerId, "partnerId");
        var partner = await FirstAsync<(long Id, string Status)>("SELECT Id, Status FROM agy.AgencyPartner WHERE Id = @partnerId AND IsDeleted = 0;", new { partnerId });
        if (partner == default) throw ValidationException.For("partnerId", "Đối tác không tồn tại.");
        if (partner.Status == "TERMINATED") throw new BusinessRuleException("AGY_PARTNER_TERMINATED", "Đối tác đã chấm dứt.");
        var v = await ValidateAsync(r, project.LegalEntityId, ct);
        var id = await Db.InTransactionAsync(async () =>
        {
            var no = $"HDPP{await ScalarAsync<long>("SELECT NEXT VALUE FOR agy.ContractNo;"):000000}";
            long newId;
            try
            {
                newId = await ScalarAsync<long>("""
                    INSERT INTO agy.AgencyContract (TenantId, LegalEntityId, ContractNo, PartnerId, ProjectId, ValidFrom, ValidTo, SignedDocumentId,
                        CommissionTermsJson, MaxActiveHolds, Note, Status, CreatedBy)
                    OUTPUT INSERTED.Id
                    VALUES (@TenantId, @LegalEntityId, @no, @partnerId, @projectId, @From, @To, @Doc, @Terms, @Max, @Note, 'DRAFT', @UserId);
                    """, new { me.TenantId, project.LegalEntityId, no, partnerId, projectId, v.From, v.To, v.Doc, v.Terms, v.Max, v.Note, me.UserId });
            }
            catch (SqlException e) when (e.Number is 2601 or 2627)
            {
                throw new ConflictException("Đối tác đã có hợp đồng phân phối (nháp, chờ duyệt hoặc đang hiệu lực) cho dự án này.", "AGY_CONTRACT_EXISTS");
            }
            await audit.WriteAsync("CREATE", Entity, newId, after: new { no, partnerId, projectId, v.From, v.To, v.Terms }, legalEntityId: project.LegalEntityId, ct: ct);
            return newId;
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    public async Task<AgencyContractDto> UpdateAsync(long id, AgencyContractRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(AgencyPermissions.ContractManage);
        var rv = Input.RowVersion(r.RowVersion);
        var c = await LoadAsync(id, AgencyPermissions.ContractManage, ct);
        if (c.Status != "DRAFT") throw new BusinessRuleException("AGY_CONTRACT_NOT_DRAFT", "Chỉ sửa hợp đồng phân phối còn nháp.");
        var v = await ValidateAsync(r, c.LegalEntityId, ct);
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE agy.AgencyContract SET ValidFrom = @From, ValidTo = @To, SignedDocumentId = @Doc, CommissionTermsJson = @Terms, MaxActiveHolds = @Max,
                        Note = @Note, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = 'DRAFT' AND RowVersion = @rv;
                    """, new { v.From, v.To, v.Doc, v.Terms, v.Max, v.Note, me.UserId, id, rv }) == 0)
                throw new ConcurrencyConflictException();
            await audit.WriteAsync("UPDATE", Entity, id, before: new { c.ValidFrom, c.ValidTo, c.CommissionTermsJson }, after: new { v.From, v.To, v.Terms },
                legalEntityId: c.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    /// <summary>Submits a draft with the signed contract file to workflow AGENCY_CONTRACT; the partner must be ACTIVE and the contract still in force.</summary>
    public async Task<AgencyContractDto> SubmitAsync(long id, ContractActionRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(AgencyPermissions.ContractManage);
        var rv = Input.RowVersion(r.RowVersion);
        var c = await LoadAsync(id, AgencyPermissions.ContractManage, ct);
        if (c.Status != "DRAFT") throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ trình duyệt hợp đồng nháp.");
        if (c.SignedDocumentId is null) throw new BusinessRuleException("AGY_SIGNED_FILE_REQUIRED", "Đính kèm bản hợp đồng phân phối đã ký trước khi trình.");
        if (c.ValidTo < clock.BusinessToday) throw new BusinessRuleException("AGY_CONTRACT_EXPIRED", "Hợp đồng đã hết hạn – sửa thời hạn trước khi trình.");
        if (c.PartnerStatus != "ACTIVE") throw new BusinessRuleException("AGY_PARTNER_NOT_ACTIVE", "Đối tác chưa được kích hoạt hoặc đang tạm ngưng.");
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE agy.AgencyContract SET Status = 'PENDING_APPROVAL', SubmittedBy = @UserId, SubmittedAt = SYSUTCDATETIME(), UpdatedAt = SYSUTCDATETIME(),
                        UpdatedBy = @UserId
                    WHERE Id = @id AND Status = 'DRAFT' AND RowVersion = @rv;
                    """, new { me.UserId, id, rv }) == 0)
                throw new ConcurrencyConflictException();
            await workflow.SubmitAsync(new WorkflowSubmission(ContractWorkflowHandler.Type, id, $"Hợp đồng phân phối {c.ContractNo} – {c.PartnerName}",
                c.ContractNo, null, c.LegalEntityId, ContractWorkflowHandler.Standard, new[] { c.CreatedBy ?? me.UserId, me.UserId }.Distinct().ToList()), ct);
            await audit.WriteAsync("SUBMIT", Entity, id, before: new { c.Status }, after: new { Status = "PENDING_APPROVAL" }, legalEntityId: c.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    public async Task<AgencyContractDto> CancelAsync(long id, ContractActionRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(AgencyPermissions.ContractManage);
        var rv = Input.RowVersion(r.RowVersion);
        var reason = Input.Reason(r.Reason);
        var c = await LoadAsync(id, AgencyPermissions.ContractManage, ct);
        if (c.Status is not ("DRAFT" or "PENDING_APPROVAL")) throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ hủy hợp đồng chưa duyệt.");
        await Db.InTransactionAsync(async () =>
        {
            if (c.Status == "PENDING_APPROVAL") await workflow.WithdrawAsync(ContractWorkflowHandler.Type, id, reason, ct);
            await SetStatusAsync(c, rv, "CANCELLED", reason, "CANCEL", ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    public Task<AgencyContractDto> SuspendAsync(long id, ContractActionRequest r, CancellationToken ct = default) =>
        LifecycleAsync(id, r, ["ACTIVE"], "SUSPENDED", "SUSPEND", ct);

    public Task<AgencyContractDto> ResumeAsync(long id, ContractActionRequest r, CancellationToken ct = default) =>
        LifecycleAsync(id, r, ["SUSPENDED"], "ACTIVE", "RESUME", ct);

    public Task<AgencyContractDto> TerminateAsync(long id, ContractActionRequest r, CancellationToken ct = default) =>
        LifecycleAsync(id, r, ["ACTIVE", "SUSPENDED"], "TERMINATED", "TERMINATE", ct);

    private async Task<AgencyContractDto> LifecycleAsync(long id, ContractActionRequest r, string[] from, string to, string action, CancellationToken ct)
    {
        permissions.Ensure(AgencyPermissions.ContractApprove);
        var rv = Input.RowVersion(r.RowVersion);
        var reason = Input.Reason(r.Reason);
        var c = await LoadAsync(id, AgencyPermissions.ContractApprove, ct);
        if (!from.Contains(c.Status)) throw new BusinessRuleException("INVALID_TRANSITION", $"Không thể chuyển hợp đồng từ {c.Status} sang {to}.");
        if (to == "ACTIVE" && c.PartnerStatus != "ACTIVE") throw new BusinessRuleException("AGY_PARTNER_NOT_ACTIVE", "Đối tác chưa hoạt động lại.");
        await Db.InTransactionAsync(() => SetStatusAsync(c, rv, to, reason, action, ct), ct: ct);
        return await GetAsync(id, ct);
    }

    private async Task SetStatusAsync(Row c, byte[] rv, string to, string reason, string action, CancellationToken ct)
    {
        if (await ExecAsync("""
                UPDATE agy.AgencyContract SET Status = @to, StatusReason = @reason, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                WHERE Id = @Id AND Status = @Status AND RowVersion = @rv;
                """, new { to, reason, me.UserId, c.Id, c.Status, rv }) == 0)
            throw new ConcurrencyConflictException();
        await audit.WriteAsync(action, Entity, c.Id, before: new { c.Status }, after: new { Status = to, reason }, legalEntityId: c.LegalEntityId, ct: ct);
    }

    // ------------------------------------------------------------------------------------------------------------- allocations

    public async Task<AgencyContractDto> AllocateAsync(long id, AllocationRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(AgencyPermissions.AllocationManage);
        var c = await LoadAsync(id, AgencyPermissions.AllocationManage, ct);
        if (c.Status is not ("DRAFT" or "PENDING_APPROVAL" or "ACTIVE" or "SUSPENDED"))
            throw new BusinessRuleException("AGY_CONTRACT_CLOSED", "Hợp đồng phân phối đã kết thúc.");
        if ((r.PropertyId is null) == (r.SubdivisionId is null)) throw ValidationException.For("propertyId", "Chọn đúng một: căn hoặc phân khu.");
        if (r.PropertyId is { } pid)
        {
            var p = await properties.GetAsync(pid, ct);
            if (p is null || p.ProjectId != c.ProjectId) throw ValidationException.For("propertyId", "Căn không thuộc dự án của hợp đồng.");
        }
        if (r.SubdivisionId is { } sid)
        {
            var s = await projects.GetSubdivisionAsync(sid, ct);
            if (s is null || s.ProjectId != c.ProjectId) throw ValidationException.For("subdivisionId", "Phân khu không thuộc dự án của hợp đồng.");
        }
        var from = r.ValidFrom ?? clock.BusinessToday;
        if (from < c.ValidFrom || from > c.ValidTo) throw ValidationException.For("validFrom", "Ngày hiệu lực phải nằm trong thời hạn hợp đồng.");
        if (r.ValidTo is { } to && (to < from || to > c.ValidTo)) throw ValidationException.For("validTo", "Ngày kết thúc phải trong thời hạn hợp đồng.");
        await Db.InTransactionAsync(async () =>
        {
            long newId;
            try
            {
                newId = await ScalarAsync<long>("""
                    INSERT INTO agy.DistributionAllocation (TenantId, ContractId, ProjectId, SubdivisionId, PropertyId, IsExclusive, ValidFrom, ValidTo, Status, CreatedBy)
                    VALUES (@TenantId, @id, @ProjectId, @SubdivisionId, @PropertyId, @excl, @from, @ValidTo, 'ACTIVE', @UserId);
                    SELECT CAST(SCOPE_IDENTITY() AS bigint);
                    """, new { me.TenantId, id, c.ProjectId, r.SubdivisionId, r.PropertyId, excl = r.IsExclusive ?? false, from, r.ValidTo, me.UserId });
            }
            catch (SqlException e) when (e.Number == 51122 && e.Message.Contains("AGY_ALLOCATION_EXCLUSIVE"))
            {
                throw new BusinessRuleException("AGY_ALLOCATION_EXCLUSIVE", "Căn / phân khu đang được giao độc quyền (hoặc đã giao cho đại lý khác khi giao độc quyền).");
            }
            await audit.WriteAsync("ALLOCATE", Entity, id, after: new { allocationId = newId, r.PropertyId, r.SubdivisionId, r.IsExclusive, from, r.ValidTo },
                legalEntityId: c.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    public async Task<AgencyContractDto> RevokeAsync(long allocationId, RevokeRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(AgencyPermissions.AllocationManage);
        var reason = Input.Reason(r.Reason);
        var contractId = await FirstAsync<long?>("SELECT ContractId FROM agy.DistributionAllocation WHERE Id = @allocationId;", new { allocationId })
                         ?? throw new NotFoundException("Phân giỏ", allocationId);
        var c = await LoadAsync(contractId, AgencyPermissions.AllocationManage, ct);
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE agy.DistributionAllocation SET Status = 'REVOKED', RevokedBy = @UserId, RevokedAt = SYSUTCDATETIME(), RevokeReason = @reason,
                        UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @allocationId AND Status = 'ACTIVE';
                    """, new { me.UserId, reason, allocationId }) == 0)
                throw new BusinessRuleException("INVALID_TRANSITION", "Phân giỏ đã được thu hồi.");
            await audit.WriteAsync("REVOKE_ALLOCATION", Entity, contractId, after: new { allocationId, reason }, legalEntityId: c.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(contractId, ct);
    }

    // ------------------------------------------------------------------------------------------------------------------ reads

    public async Task<AgencyContractDto> GetAsync(long id, CancellationToken ct = default)
    {
        permissions.Ensure(AgencyPermissions.ContractView);
        var c = await LoadAsync(id, AgencyPermissions.ContractView, ct);
        var rows = (await QueryAsync<AllocRow>("""
            SELECT a.Id, a.SubdivisionId, a.PropertyId, a.IsExclusive, a.ValidFrom, a.ValidTo, a.Status, a.RevokedBy, a.RevokedAt, a.RevokeReason, a.CreatedBy,
                   a.CreatedAt
            FROM agy.DistributionAllocation a
            WHERE a.ContractId = @id ORDER BY a.Status, a.Id;
            """, new { id })).ToList();
        var codes = await properties.CodesAsync(rows.Where(a => a.PropertyId is not null).Select(a => a.PropertyId!.Value).Distinct().ToList(), ct);
        var subs = rows.Any(a => a.SubdivisionId is not null)
            ? (await projects.ListSubdivisionsAsync(c.ProjectId, ct)).ToDictionary(x => x.Id, x => x.SubdivisionCode)
            : new Dictionary<long, string>();
        return Map(c, rows.Select(a => new AllocationDto(a.Id, a.SubdivisionId, a.SubdivisionId is { } sd ? subs.GetValueOrDefault(sd) : null, a.PropertyId,
            a.PropertyId is { } pd ? codes.GetValueOrDefault(pd) : null, a.IsExclusive, a.ValidFrom,
            a.ValidTo, a.Status, a.RevokedBy, a.RevokedAt, a.RevokeReason, a.CreatedBy, a.CreatedAt)).ToList());
    }

    public async Task<PagedResult<AgencyContractDto>> ListAsync(long? partnerId, long? projectId, string? status, int page = 1, int pageSize = 50,
        CancellationToken ct = default)
    {
        permissions.Ensure(AgencyPermissions.ContractView);
        var scope = await access.ForPermissionAsync(AgencyPermissions.ContractView, ct);
        page = Math.Max(1, page);
        var size = Math.Clamp(pageSize, 1, 200);
        var prm = new
        {
            partnerId, projectId, status = Input.OptionalOneOf(status, "status", Statuses), all = scope.All,
            projectIds = scope.ProjectIds.DefaultIfEmpty(-1).ToArray(), skip = (page - 1) * size, size,
        };
        const string where = """
            WHERE c.IsDeleted = 0 AND (@all = 1 OR c.ProjectId IN @projectIds) AND (@partnerId IS NULL OR c.PartnerId = @partnerId)
              AND (@projectId IS NULL OR c.ProjectId = @projectId) AND (@status IS NULL OR c.Status = @status)
            """;
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) FROM agy.AgencyContract c {where};", prm);
        var rows = await QueryAsync<Row>($"{Select} {where} ORDER BY c.Id DESC OFFSET @skip ROWS FETCH NEXT @size ROWS ONLY;", prm);
        return new PagedResult<AgencyContractDto>(rows.Select(x => Map(x, [])).ToList(), page, size, total);
    }

    internal async Task<Row> LoadAsync(long id, string permission, CancellationToken ct)
    {
        var c = await FirstAsync<Row>($"{Select} WHERE c.Id = @id AND c.IsDeleted = 0;", new { id });
        if (c is null || !(await access.ForPermissionAsync(permission, ct)).Allows(c.ProjectId)) throw new NotFoundException("Hợp đồng phân phối", id);
        return c;
    }

    private async Task<(DateOnly From, DateOnly To, long? Doc, string Terms, short? Max, string? Note)> ValidateAsync(AgencyContractRequest r, long legalEntityId,
        CancellationToken ct)
    {
        var from = Input.Required(r.ValidFrom, "validFrom");
        var to = Input.Required(r.ValidTo, "validTo");
        if (to < from) throw ValidationException.For("validTo", "Ngày kết thúc không được trước ngày bắt đầu.");
        if (r.MaxActiveHolds is < 1) throw ValidationException.For("maxActiveHolds", "Tối thiểu 1.");
        if (r.SignedDocumentId is { } docId)
        {
            var doc = await documents.GetAsync(docId, ct);
            if (doc is null || doc.LegalEntityId != legalEntityId) throw ValidationException.For("signedDocumentId", "Tài liệu không tồn tại hoặc không thuộc pháp nhân.");
        }
        return (from, to, r.SignedDocumentId, CommissionTerms(r.CommissionTerms), r.MaxActiveHolds, Input.Optional(r.Note, "note", 2000));
    }

    /// <summary>
    /// The commission terms as written in the signed contract: basis, a rate and/or a fixed amount per unit, the payment condition in words.
    /// Stored for the commission slice (BQ-33); nothing here computes or pays a commission.
    /// </summary>
    internal static string CommissionTerms(JsonElement? terms)
    {
        if (terms is not { ValueKind: JsonValueKind.Object } t) throw ValidationException.For("commissionTerms", "Bắt buộc: điều khoản hoa hồng theo hợp đồng đã ký.");
        string Str(string name, int max, bool required)
        {
            if (!t.TryGetProperty(name, out var e) || e.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(e.GetString()))
                return required ? throw ValidationException.For($"commissionTerms.{name}", "Bắt buộc.") : "";
            var s = e.GetString()!.Trim();
            return s.Length <= max ? s : throw ValidationException.For($"commissionTerms.{name}", $"Tối đa {max} ký tự.");
        }
        decimal? Num(string name, decimal min, decimal max)
        {
            if (!t.TryGetProperty(name, out var e) || e.ValueKind == JsonValueKind.Null) return null;
            if (e.ValueKind != JsonValueKind.Number || !e.TryGetDecimal(out var d) || d < min || d > max)
                throw ValidationException.For($"commissionTerms.{name}", $"Số từ {min} đến {max}.");
            return d;
        }
        var basis = Str("basis", 20, true);
        if (!Bases.Contains(basis)) throw ValidationException.For("commissionTerms.basis", $"Một trong: {string.Join(", ", Bases)}.");
        var rate = Num("ratePct", 0, 100);
        var fixedAmount = Num("fixedAmountPerUnit", 0, 100_000_000_000m);
        if (rate is null && fixedAmount is null) throw ValidationException.For("commissionTerms.ratePct", "Ghi tỷ lệ % hoặc số tiền cố định mỗi căn theo hợp đồng.");
        var condition = Str("paymentCondition", 1000, true);
        var clause = Str("contractClause", 255, false);
        return JsonSerializer.Serialize(new { basis, ratePct = rate, fixedAmountPerUnit = fixedAmount, paymentCondition = condition,
            contractClause = clause.Length == 0 ? null : clause });
    }

    private static AgencyContractDto Map(Row c, IReadOnlyList<AllocationDto> allocations) => new(c.Id, c.ContractNo, c.LegalEntityId, c.PartnerId, c.PartnerCode,
        c.PartnerName, c.ProjectId, c.ValidFrom, c.ValidTo, c.SignedDocumentId, c.CommissionTermsJson, c.MaxActiveHolds, c.Note, c.Status, c.SubmittedBy,
        c.SubmittedAt, c.ApprovedBy, c.ApprovedAt, c.StatusReason, c.CreatedBy, c.CreatedAt, Convert.ToBase64String(c.RowVersion), allocations);

    internal const string Select = """
        SELECT c.Id, c.ContractNo, c.LegalEntityId, c.PartnerId, p.PartnerCode, p.PartnerName, p.Status AS PartnerStatus, c.ProjectId, c.ValidFrom, c.ValidTo,
               c.SignedDocumentId, c.CommissionTermsJson, c.MaxActiveHolds, c.Note, c.Status, c.SubmittedBy, c.SubmittedAt, c.ApprovedBy, c.ApprovedAt,
               c.StatusReason, c.CreatedBy, c.CreatedAt, c.RowVersion
        FROM agy.AgencyContract c JOIN agy.AgencyPartner p ON p.Id = c.PartnerId
        """;

    internal sealed record Row(long Id, string ContractNo, long LegalEntityId, long PartnerId, string PartnerCode, string PartnerName, string PartnerStatus,
        long ProjectId, DateOnly ValidFrom, DateOnly ValidTo, long? SignedDocumentId, string CommissionTermsJson, short? MaxActiveHolds, string? Note,
        string Status, long? SubmittedBy, DateTime? SubmittedAt, long? ApprovedBy, DateTime? ApprovedAt, string? StatusReason, long? CreatedBy,
        DateTime CreatedAt, byte[] RowVersion);

    private sealed record AllocRow(long Id, long? SubdivisionId, long? PropertyId, bool IsExclusive,
        DateOnly ValidFrom, DateOnly? ValidTo, string Status, long? RevokedBy, DateTime? RevokedAt, string? RevokeReason, long? CreatedBy, DateTime CreatedAt);
}

/// <summary>Approval of a distribution contract (workflow AGENCY_CONTRACT): approved → ACTIVE, never by its author; rejected / returned → DRAFT.</summary>
public sealed class ContractWorkflowHandler(IDbSession db, IAuditLog audit, IClock clock) : RepositoryBase(db), IWorkflowDocumentHandler
{
    public const string Type = "AGENCY_CONTRACT";
    public const string Standard = "STANDARD";

    public static WorkflowDocumentType Registration => new(Type, "Duyệt hợp đồng phân phối đại lý", AgencyModule.Code, AgencyPermissions.ContractApprove, [Standard]);

    public string DocumentType => Type;

    public async Task OnApprovedAsync(WorkflowOutcome o, CancellationToken ct)
    {
        var c = await LoadAsync(o.DocumentId);
        var self = WorkflowSelfApproval.Check(o, "Người lập hợp đồng không tự duyệt.", c.CreatedBy);   // ADR-129
        if (c.PartnerStatus != "ACTIVE") throw new BusinessRuleException("AGY_PARTNER_NOT_ACTIVE", "Đối tác không còn hoạt động.");
        await SetAsync(o, c, "ACTIVE", "APPROVE", true, ct, self);
    }

    public async Task OnRejectedAsync(WorkflowOutcome o, CancellationToken ct) => await SetAsync(o, await LoadAsync(o.DocumentId), "DRAFT", "REJECT", false, ct);
    public async Task OnReturnedAsync(WorkflowOutcome o, CancellationToken ct) => await SetAsync(o, await LoadAsync(o.DocumentId), "DRAFT", "RETURN", false, ct);
    public async Task OnCancelledAsync(WorkflowOutcome o, CancellationToken ct) => await SetAsync(o, await LoadAsync(o.DocumentId), "DRAFT", "WITHDRAW", false, ct);

    private async Task<(long Id, long LegalEntityId, string Status, long? CreatedBy, string PartnerStatus)> LoadAsync(long id)
    {
        var c = await FirstAsync<(long Id, long LegalEntityId, string Status, long? CreatedBy, string PartnerStatus)>("""
            SELECT c.Id, c.LegalEntityId, c.Status, c.CreatedBy, p.Status
            FROM agy.AgencyContract c WITH (UPDLOCK, ROWLOCK) JOIN agy.AgencyPartner p ON p.Id = c.PartnerId
            WHERE c.Id = @id AND c.IsDeleted = 0;
            """, new { id });
        if (c == default) throw new NotFoundException("Hợp đồng phân phối", id);
        if (c.Status != "PENDING_APPROVAL") throw new BusinessRuleException("INVALID_TRANSITION", "Hợp đồng không ở trạng thái chờ duyệt.");
        return c;
    }

    private async Task SetAsync(WorkflowOutcome o, (long Id, long LegalEntityId, string Status, long? CreatedBy, string PartnerStatus) c, string to,
        string action, bool approve, CancellationToken ct, bool self = false)
    {
        await ExecAsync("""
            UPDATE agy.AgencyContract SET Status = @to, ApprovedBy = CASE WHEN @approve = 1 THEN @ActorUserId END, SelfApproved = CASE WHEN @approve = 1 AND @self = 1 THEN 1 ELSE 0 END,
                ApprovedAt = CASE WHEN @approve = 1 THEN @now END, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @ActorUserId
            WHERE Id = @Id AND Status = 'PENDING_APPROVAL';
            """, new { to, approve, self, o.ActorUserId, now = clock.UtcNow, c.Id });
        await audit.WriteAsync(action, DistributionService.Entity, c.Id, before: new { c.Status }, after: new { Status = to, o.Comment, WorkflowInstanceId = o.InstanceId },
            legalEntityId: c.LegalEntityId, ct: ct);
    }
}
