using System.Text.Json;
using LandBase.Modules.Agency.Contracts;
using LandBase.Modules.Project.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;
using Microsoft.Data.SqlClient;

namespace LandBase.Modules.Agency.Commission;

public sealed record CommissionPolicyRequest(long? LegalEntityId, string? PolicyCode, string? PolicyName, DateOnly? EffectiveFrom, DateOnly? EffectiveTo,
    int? Priority, JsonElement? Scope, JsonElement? Rules, JsonElement? Stages, string? ClawbackMode, string? Description, string? RowVersion = null);
public sealed record CommissionPolicyActionRequest(string? RowVersion, string? Reason = null);

/// <summary>A sample deal for the simulator (amounts in VND, before / after VAT as named).</summary>
public sealed record SimulationDealInput(string? Label, long? ProjectId, string? PropertyType, decimal? ListPriceExVat, decimal? DiscountTotal,
    decimal? LandValueDeductible, decimal? VatAmount, decimal? MaintenanceFee, DateOnly? CountDate);
/// <param name="PartnerId">Use the real past transactions of this partner (read-only) instead of sample deals.</param>
public sealed record SimulationRequest(IReadOnlyList<SimulationDealInput>? Deals, long? PartnerId, DateOnly? AsOf);
public sealed record SimulationDeal(long Ref, string Label, CommissionPrice Price, DateOnly? CountDate, CommissionDealResult Result);
public sealed record SimulationResult(long PolicyId, string PolicyCode, int VersionNo, string Status, DateOnly AsOf, IReadOnlyList<SimulationDeal> Deals,
    IReadOnlyList<CommissionBonusResult> Bonuses, decimal Total, string Note);

public sealed record CommissionPolicyDto(long Id, long LegalEntityId, string PolicyCode, string PolicyName, int VersionNo, DateOnly EffectiveFrom,
    DateOnly? EffectiveTo, int Priority, JsonElement Scope, JsonElement Rules, JsonElement Stages, string ClawbackMode, string? Description, string Status,
    long? SubmittedBy, DateTime? SubmittedAt, long? ApprovedBy, DateTime? ApprovedAt, long? RetiredBy, DateTime? RetiredAt, string? RetireReason,
    long? CreatedBy, DateTime CreatedAt, string RowVersion);

public sealed record CommissionPolicyRow(long Id, long LegalEntityId, string PolicyCode, string PolicyName, int VersionNo, DateOnly EffectiveFrom,
    DateOnly? EffectiveTo, int Priority, string ScopeJson, string RulesJson, string StagesJson, string ClawbackMode, string? Description, string Status,
    long? SubmittedBy, DateTime? SubmittedAt, long? ApprovedBy, DateTime? ApprovedAt, long? RetiredBy, DateTime? RetiredAt, string? RetireReason,
    long? CreatedBy, DateTime CreatedAt, byte[] RowVersion)
{
    public CommissionPolicyDto ToDto()
    {
        static JsonElement J(string s) { using var d = JsonDocument.Parse(s); return d.RootElement.Clone(); }
        return new(Id, LegalEntityId, PolicyCode, PolicyName, VersionNo, EffectiveFrom, EffectiveTo, Priority, J(ScopeJson), J(RulesJson), J(StagesJson),
            ClawbackMode, Description, Status, SubmittedBy, SubmittedAt, ApprovedBy, ApprovedAt, RetiredBy, RetiredAt, RetireReason, CreatedBy, CreatedAt,
            Convert.ToBase64String(RowVersion));
    }
}

/// <summary>
/// Commission policies of M10 (ADR-076, BQ-33): the company configures each form – percent of a chosen base, fixed per unit, tiered (whole / marginal),
/// bonus on targets, overrides per project / property type, caps – plus earning stages and the clawback mode, as validated JSON (no formula). A DRAFT is
/// edited, simulated, submitted to workflow AGENCY_COMMISSION_POLICY and approved by someone else; an ACTIVE version never changes (new version instead).
/// </summary>
public sealed class CommissionPolicyService(IDbSession db, ICurrentUser me, IPermissionChecker permissions, IProjectDirectory projects,
    IWorkflowEngine workflow, IAuditLog audit, IClock clock, IAgencyDealSource deals) : RepositoryBase(db)
{
    public const string Entity = "agy.CommissionPolicy";
    public static readonly string[] Statuses = ["DRAFT", "PENDING_APPROVAL", "ACTIVE", "RETIRED"];

    internal const string Select = """
        SELECT Id, LegalEntityId, PolicyCode, PolicyName, VersionNo, EffectiveFrom, EffectiveTo, Priority, ScopeJson, RulesJson, StagesJson, ClawbackMode,
               Description, Status, SubmittedBy, SubmittedAt, ApprovedBy, ApprovedAt, RetiredBy, RetiredAt, RetireReason, CreatedBy, CreatedAt, RowVersion
        FROM agy.CommissionPolicy
        """;

    public async Task<IReadOnlyList<CommissionPolicyDto>> ListAsync(string? status, CancellationToken ct = default)
    {
        permissions.Ensure(AgencyPermissions.CommissionView);
        var s = Input.OptionalOneOf(status, "status", Statuses);
        return (await QueryAsync<CommissionPolicyRow>($"{Select} WHERE IsDeleted = 0 AND (@s IS NULL OR Status = @s) ORDER BY PolicyCode, VersionNo DESC;", new { s }))
            .Select(r => r.ToDto()).ToList();
    }

    public async Task<CommissionPolicyDto> GetAsync(long id, CancellationToken ct = default)
    {
        permissions.Ensure(AgencyPermissions.CommissionView);
        return (await LoadAsync(id)).ToDto();
    }

    public async Task<CommissionPolicyDto> CreateAsync(CommissionPolicyRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(AgencyPermissions.CommissionPolicyManage);
        var le = Input.Required(r.LegalEntityId, "legalEntityId");
        if (!me.LegalEntityIds.Contains(le)) throw ValidationException.For("legalEntityId", "Pháp nhân không thuộc phạm vi làm việc.");
        var code = Input.Code(r.PolicyCode, "policyCode");
        var f = await FieldsAsync(r, le, ct);
        var id = await Db.InTransactionAsync(async () =>
        {
            if (await ScalarAsync<int>("SELECT COUNT(*) FROM agy.CommissionPolicy WHERE PolicyCode = @code AND IsDeleted = 0;", new { code }) > 0)
                throw new ConflictException($"Mã chính sách '{code}' đã có; tạo phiên bản mới từ phiên bản hiện có.", "AGY_COMMISSION_POLICY_EXISTS");
            var newId = await InsertAsync(le, code, 1, f);
            await audit.WriteAsync("CREATE", Entity, newId, after: new { code, f.Name, f.From, f.To, f.Priority, f.Scope, f.Rules, f.Stages, f.Clawback },
                legalEntityId: le, ct: ct);
            return newId;
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    public async Task<CommissionPolicyDto> UpdateAsync(long id, CommissionPolicyRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(AgencyPermissions.CommissionPolicyManage);
        var rv = Input.RowVersion(r.RowVersion);
        var p = await LoadAsync(id);
        if (p.Status != "DRAFT")
            throw new BusinessRuleException("AGY_COMMISSION_POLICY_IMMUTABLE", "Chỉ sửa phiên bản nháp; phiên bản đã trình / đang áp dụng không đổi – tạo phiên bản mới.");
        if (r.PolicyCode is not null && Input.Code(r.PolicyCode, "policyCode") != p.PolicyCode) throw ValidationException.For("policyCode", "Không đổi mã chính sách.");
        var f = await FieldsAsync(r, p.LegalEntityId, ct);
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE agy.CommissionPolicy SET PolicyName = @Name, EffectiveFrom = @From, EffectiveTo = @To, Priority = @Priority, ScopeJson = @Scope,
                        RulesJson = @Rules, StagesJson = @Stages, ClawbackMode = @Clawback, Description = @Description, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = 'DRAFT' AND RowVersion = @rv;
                    """, new { f.Name, f.From, f.To, f.Priority, f.Scope, f.Rules, f.Stages, f.Clawback, f.Description, me.UserId, id, rv }) == 0)
                throw new ConcurrencyConflictException();
            await audit.WriteAsync("UPDATE", Entity, id, before: new { p.ScopeJson, p.RulesJson, p.StagesJson, p.ClawbackMode, p.Priority },
                after: new { f.Scope, f.Rules, f.Stages, f.Clawback, f.Priority }, legalEntityId: p.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    /// <summary>A new DRAFT copied from a version; refused while another version of the code is a draft or pending.</summary>
    public async Task<CommissionPolicyDto> NewVersionAsync(long id, CancellationToken ct = default)
    {
        permissions.Ensure(AgencyPermissions.CommissionPolicyManage);
        var src = await LoadAsync(id);
        var newId = await Db.InTransactionAsync(async () =>
        {
            var versions = (await QueryAsync<(int VersionNo, string Status)>("""
                SELECT VersionNo, Status FROM agy.CommissionPolicy WITH (UPDLOCK, HOLDLOCK) WHERE PolicyCode = @PolicyCode AND IsDeleted = 0;
                """, new { src.PolicyCode })).ToList();
            if (versions.Any(v => v.Status is "DRAFT" or "PENDING_APPROVAL"))
                throw new BusinessRuleException("AGY_COMMISSION_POLICY_CONFLICT", "Chính sách này đang có một phiên bản nháp hoặc chờ duyệt.");
            var no = versions.Max(v => v.VersionNo) + 1;
            var created = await InsertAsync(src.LegalEntityId, src.PolicyCode, no, new Fields(src.PolicyName, src.EffectiveFrom, src.EffectiveTo, src.Priority,
                src.ScopeJson, src.RulesJson, src.StagesJson, src.ClawbackMode, src.Description));
            await audit.WriteAsync("CREATE_VERSION", Entity, created, after: new { fromId = id, src.PolicyCode, versionNo = no }, legalEntityId: src.LegalEntityId, ct: ct);
            return created;
        }, ct: ct);
        return await GetAsync(newId, ct);
    }

    public async Task<CommissionPolicyDto> SubmitAsync(long id, CommissionPolicyActionRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(AgencyPermissions.CommissionPolicyManage);
        var rv = Input.RowVersion(r.RowVersion);
        var p = await LoadAsync(id);
        if (p.Status != "DRAFT") throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ trình duyệt phiên bản nháp.");
        var loaded = LoadedPolicy.From(p);
        await Db.InTransactionAsync(async () =>
        {
            await EnsureNotAmbiguousAsync(loaded);
            if (await ExecAsync("""
                    UPDATE agy.CommissionPolicy SET Status = 'PENDING_APPROVAL', SubmittedBy = @UserId, SubmittedAt = SYSUTCDATETIME(), UpdatedAt = SYSUTCDATETIME(),
                        UpdatedBy = @UserId
                    WHERE Id = @id AND Status = 'DRAFT' AND RowVersion = @rv;
                    """, new { me.UserId, id, rv }) == 0)
                throw new ConcurrencyConflictException();
            await workflow.SubmitAsync(new WorkflowSubmission(CommissionPolicyWorkflowHandler.Type, id,
                $"Chính sách hoa hồng đại lý {p.PolicyCode} – {p.PolicyName} (phiên bản {p.VersionNo})", $"{p.PolicyCode}-V{p.VersionNo}", null, p.LegalEntityId,
                ExcludedApproverIds: new[] { p.CreatedBy ?? me.UserId, me.UserId }.Distinct().ToList()), ct);
            await audit.WriteAsync("SUBMIT", Entity, id, before: new { p.Status }, after: new { Status = "PENDING_APPROVAL" }, legalEntityId: p.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    /// <summary>Stops an ACTIVE version from being used for new deals (deals already calculated under it keep it). Approver permission and a reason.</summary>
    public async Task<CommissionPolicyDto> RetireAsync(long id, CommissionPolicyActionRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(AgencyPermissions.CommissionPolicyApprove);
        var rv = Input.RowVersion(r.RowVersion);
        var reason = Input.Reason(r.Reason);
        var p = await LoadAsync(id);
        if (p.Status != "ACTIVE") throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ ngừng áp dụng phiên bản đang áp dụng.");
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE agy.CommissionPolicy SET Status = 'RETIRED', RetiredBy = @UserId, RetiredAt = SYSUTCDATETIME(), RetireReason = @reason,
                        UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = 'ACTIVE' AND RowVersion = @rv;
                    """, new { me.UserId, reason, id, rv }) == 0)
                throw new ConcurrencyConflictException();
            await audit.WriteAsync("RETIRE", Entity, id, before: new { p.Status }, after: new { Status = "RETIRED", reason }, legalEntityId: p.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    // ------------------------------------------------------------------ simulator

    /// <summary>
    /// "Thử chính sách": runs a policy version (any status, typically a DRAFT) against sample deals or the real past deals of a partner, as if every deal
    /// fell under it. Read-only: nothing is stored, no line is created.
    /// </summary>
    public async Task<SimulationResult> SimulateAsync(long id, SimulationRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(AgencyPermissions.CommissionPolicyManage);
        var p = LoadedPolicy.From(await LoadAsync(id));
        var asOf = r.AsOf ?? clock.BusinessToday;
        var inputs = new List<(string Label, CommissionDeal Deal)>();
        if (r.PartnerId is { } partnerId)
        {
            if (r.Deals is { Count: > 0 }) throw ValidationException.For("deals", "Chọn một: mẫu nhập tay hoặc giao dịch thật của đại lý.");
            foreach (var d in (await deals.DealsAsync(partnerId, ct)).Where(d => d.Facts.LegalEntityId == p.Row.LegalEntityId))
            {
                var f = d.Facts;
                DateOnly? count = p.Rules.Period?.CountOn == CommissionTriggers.ContractSigned ? Date(f.ContractSignedAt) : Date(f.DepositPaidAt);
                inputs.Add(($"{f.TransactionNo} ({f.Status})", new CommissionDeal(f.TransactionId, f.ProjectId, d.PropertyType, CommissionEngine.Price(f),
                    f.IsActive ? count : null)));
            }
        }
        else
        {
            if (r.Deals is not { Count: > 0 and <= 200 }) throw ValidationException.For("deals", "Nhập từ 1 đến 200 giao dịch mẫu.");
            var i = 0;
            foreach (var d in r.Deals)
            {
                var f = $"deals[{i}]";
                i++;
                var list = Input.Required(d.ListPriceExVat, $"{f}.listPriceExVat");
                var discount = d.DiscountTotal ?? 0;
                var land = d.LandValueDeductible ?? 0;
                var vat = d.VatAmount ?? 0;
                var fund = d.MaintenanceFee ?? 0;
                if (list <= 0 || discount < 0 || discount >= list || land < 0 || land > list - discount || vat < 0 || fund < 0)
                    throw ValidationException.For(f, "Giá, chiết khấu, giá trị đất, VAT, phí bảo trì không hợp lệ.");
                var net = list - discount;
                inputs.Add((string.IsNullOrWhiteSpace(d.Label) ? $"Mẫu {i}" : d.Label.Trim(),
                    new CommissionDeal(i, d.ProjectId ?? 0, d.PropertyType, new CommissionPrice(list, discount, net, land, vat, fund, net + vat + fund), d.CountDate)));
            }
        }
        var calc = CommissionCalculator.Calculate(p.Rules, p.Stages, inputs.Select(x => x.Deal).ToList(), asOf);
        var result = calc.Deals.Select((x, k) => new SimulationDeal(x.TransactionId, inputs[k].Label, inputs[k].Deal.Price, inputs[k].Deal.CountDate, x)).ToList();
        return new SimulationResult(p.Row.Id, p.Row.PolicyCode, p.Row.VersionNo, p.Row.Status, asOf, result, calc.Bonuses,
            result.Sum(x => x.Result.Total) + calc.Bonuses.Sum(b => b.Amount),
            "Thử nghiệm, không lưu. Số tiền chưa gồm VAT; thuế trên hoa hồng và hạch toán chưa áp dụng (BQ-24, BQ-33).");

        DateOnly? Date(DateTime? t) => t is { } v ? clock.ToBusinessDate(v) : null;
    }

    // ------------------------------------------------------------------ internals

    internal async Task<CommissionPolicyRow> LoadAsync(long id) =>
        await FirstAsync<CommissionPolicyRow>($"{Select} WHERE Id = @id AND IsDeleted = 0;", new { id }) ?? throw new NotFoundException("Chính sách hoa hồng", id);

    /// <summary>
    /// Refuses a version that would tie with another ACTIVE policy (other code, same legal entity and priority, overlapping dates and scope):
    /// the engine could not decide between them (like WF_DEFINITION_AMBIGUOUS).
    /// </summary>
    internal Task EnsureNotAmbiguousAsync(LoadedPolicy p) => new CommissionPolicyAmbiguity(Db).EnsureAsync(p);

    private sealed record Fields(string Name, DateOnly From, DateOnly? To, int Priority, string Scope, string Rules, string Stages, string Clawback,
        string? Description);

    private async Task<Fields> FieldsAsync(CommissionPolicyRequest r, long le, CancellationToken ct)
    {
        var name = Input.Text(r.PolicyName, "policyName", 255);
        var from = Input.Required(r.EffectiveFrom, "effectiveFrom");
        if (r.EffectiveTo is { } to && to < from) throw ValidationException.For("effectiveTo", "Ngày kết thúc không trước ngày hiệu lực.");
        var priority = Input.Required(r.Priority, "priority");
        if (priority is < 0 or > 1000) throw ValidationException.For("priority", "Từ 0 đến 1000 (số lớn hơn được ưu tiên).");
        if (r.Scope is not { ValueKind: JsonValueKind.Object } scopeEl) throw ValidationException.For("scope", "Bắt buộc: phạm vi áp dụng.");
        if (r.Rules is not { ValueKind: JsonValueKind.Object } rulesEl) throw ValidationException.For("rules", "Bắt buộc: hình thức tính.");
        if (r.Stages is not { ValueKind: JsonValueKind.Array } stagesEl) throw ValidationException.For("stages", "Bắt buộc: giai đoạn ghi nhận.");
        var scope = CommissionConfig.ParseScope(scopeEl, "scope");
        var rules = CommissionConfig.ParseRules(rulesEl, "rules");
        CommissionConfig.ParseStages(stagesEl, "stages");
        var clawback = CommissionConfig.ParseClawback(r.ClawbackMode);
        foreach (var pid in scope.ProjectIds.Concat(rules.Overrides.Where(o => o.ProjectId is not null).Select(o => o.ProjectId!.Value)).Distinct())
        {
            var project = await projects.GetProjectAsync(pid, ct);
            if (project is null || project.LegalEntityId != le) throw ValidationException.For("scope.projectIds", $"Dự án {pid} không thuộc pháp nhân của chính sách.");
        }
        if (scope.PartnerIds.Length > 0
            && await ScalarAsync<int>("SELECT COUNT(*) FROM agy.AgencyPartner WHERE Id IN @ids AND IsDeleted = 0;", new { ids = scope.PartnerIds }) != scope.PartnerIds.Length)
            throw ValidationException.For("scope.partnerIds", "Có đối tác không tồn tại.");
        if (scope.DistributionContractIds.Length > 0
            && await ScalarAsync<int>("SELECT COUNT(*) FROM agy.AgencyContract WHERE Id IN @ids AND IsDeleted = 0 AND LegalEntityId = @le;",
                new { ids = scope.DistributionContractIds, le }) != scope.DistributionContractIds.Length)
            throw ValidationException.For("scope.distributionContractIds", "Có hợp đồng phân phối không tồn tại hoặc không thuộc pháp nhân.");
        return new Fields(name, from, r.EffectiveTo, priority, scopeEl.GetRawText(), rulesEl.GetRawText(), stagesEl.GetRawText(), clawback,
            Input.Optional(r.Description, "description", 2000));
    }

    private async Task<long> InsertAsync(long le, string code, int versionNo, Fields f)
    {
        try
        {
            return await ScalarAsync<long>("""
                INSERT INTO agy.CommissionPolicy (TenantId, LegalEntityId, PolicyCode, PolicyName, VersionNo, EffectiveFrom, EffectiveTo, Priority, ScopeJson, RulesJson,
                    StagesJson, ClawbackMode, Description, Status, CreatedBy)
                OUTPUT INSERTED.Id
                VALUES (@TenantId, @le, @code, @Name, @versionNo, @From, @To, @Priority, @Scope, @Rules, @Stages, @Clawback, @Description, 'DRAFT', @UserId);
                """, new { me.TenantId, le, code, f.Name, versionNo, f.From, f.To, f.Priority, f.Scope, f.Rules, f.Stages, f.Clawback, f.Description, me.UserId });
        }
        catch (SqlException e) when (e.Number is 2601 or 2627)
        {
            throw new ConflictException("Phiên bản chính sách đã tồn tại.", "AGY_COMMISSION_POLICY_EXISTS");
        }
    }
}

/// <summary>Workflow AGENCY_COMMISSION_POLICY: approved → ACTIVE (approver ≠ creator ≠ submitter, re-checks ambiguity); rejected / returned / withdrawn → DRAFT.</summary>
public sealed class CommissionPolicyWorkflowHandler(IDbSession db, IAuditLog audit, IClock clock)
    : RepositoryBase(db), IWorkflowDocumentHandler
{
    public const string Type = "AGENCY_COMMISSION_POLICY";
    public static WorkflowDocumentType Registration => new(Type, "Duyệt chính sách hoa hồng đại lý", AgencyModule.Code,
        AgencyPermissions.CommissionPolicyApprove, []);
    public string DocumentType => Type;

    public async Task OnApprovedAsync(WorkflowOutcome o, CancellationToken ct)
    {
        var p = await LockAsync(o.DocumentId);
        var self = WorkflowSelfApproval.Check(o, "Người lập / trình chính sách hoa hồng không tự duyệt.", p.CreatedBy, p.SubmittedBy);   // ADR-129
        await new CommissionPolicyAmbiguity(Db).EnsureAsync(LoadedPolicy.From(p));
        await SetAsync(o, p, "ACTIVE", "APPROVE", true, ct, self);
    }

    public async Task OnRejectedAsync(WorkflowOutcome o, CancellationToken ct) => await SetAsync(o, await LockAsync(o.DocumentId), "DRAFT", "REJECT", false, ct);
    public async Task OnReturnedAsync(WorkflowOutcome o, CancellationToken ct) => await SetAsync(o, await LockAsync(o.DocumentId), "DRAFT", "RETURN", false, ct);
    public async Task OnCancelledAsync(WorkflowOutcome o, CancellationToken ct) => await SetAsync(o, await LockAsync(o.DocumentId), "DRAFT", "WITHDRAW", false, ct);

    private async Task<CommissionPolicyRow> LockAsync(long id)
    {
        var p = await FirstAsync<CommissionPolicyRow>($"{CommissionPolicyService.Select} WITH (UPDLOCK, ROWLOCK) WHERE Id = @id AND IsDeleted = 0;", new { id })
                ?? throw new NotFoundException("Chính sách hoa hồng", id);
        if (p.Status != "PENDING_APPROVAL") throw new BusinessRuleException("INVALID_TRANSITION", "Chính sách không ở trạng thái chờ duyệt.");
        return p;
    }

    private async Task SetAsync(WorkflowOutcome o, CommissionPolicyRow p, string to, string action, bool approve, CancellationToken ct, bool self = false)
    {
        await ExecAsync("""
            UPDATE agy.CommissionPolicy SET Status = @to, ApprovedBy = CASE WHEN @approve = 1 THEN @ActorUserId END, SelfApproved = CASE WHEN @approve = 1 AND @self = 1 THEN 1 ELSE 0 END,
                ApprovedAt = CASE WHEN @approve = 1 THEN @now END, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @ActorUserId
            WHERE Id = @Id AND Status = 'PENDING_APPROVAL';
            """, new { to, approve, self, o.ActorUserId, now = clock.UtcNow, p.Id });
        await audit.WriteAsync(action, CommissionPolicyService.Entity, p.Id, before: new { p.Status },
            after: new { Status = to, o.Comment, WorkflowInstanceId = o.InstanceId }, legalEntityId: p.LegalEntityId, ct: ct);
    }
}

/// <summary>
/// Overlapping ACTIVE policies with the same priority are ambiguous (ADR-076). Kept apart from <see cref="CommissionPolicyService"/> so the workflow handler
/// does not depend on a service that depends on the workflow engine (the engine resolves every handler).
/// </summary>
internal sealed class CommissionPolicyAmbiguity(IDbSession db) : RepositoryBase(db)
{
    public async Task EnsureAsync(LoadedPolicy p)
    {
        var others = (await QueryAsync<CommissionPolicyRow>($"""
            {CommissionPolicyService.Select} WITH (UPDLOCK, HOLDLOCK) WHERE Status = 'ACTIVE' AND IsDeleted = 0 AND PolicyCode <> @PolicyCode AND LegalEntityId = @LegalEntityId
              AND Priority = @Priority;
            """, new { p.Row.PolicyCode, p.Row.LegalEntityId, p.Row.Priority })).Select(LoadedPolicy.From).ToList();
        if (others.Count == 0) return;
        var contracts = (await QueryAsync<(long Id, long PartnerId)>("SELECT Id, PartnerId FROM agy.AgencyContract WHERE IsDeleted = 0;")).ToDictionary(c => c.Id, c => c.PartnerId);
        foreach (var o in others.Where(o => Overlaps(p, o, contracts)))
            throw new BusinessRuleException("AGY_COMMISSION_POLICY_AMBIGUOUS",
                $"Trùng phạm vi, thời gian và độ ưu tiên {p.Row.Priority} với chính sách {o.Row.PolicyCode} (phiên bản {o.Row.VersionNo}) – đặt độ ưu tiên khác hoặc thu hẹp phạm vi.");
    }

    internal static bool Overlaps(LoadedPolicy a, LoadedPolicy b, IReadOnlyDictionary<long, long> contractPartner)
    {
        static bool Dates(CommissionPolicyRow x, CommissionPolicyRow y) =>
            x.EffectiveFrom <= (y.EffectiveTo ?? DateOnly.MaxValue) && y.EffectiveFrom <= (x.EffectiveTo ?? DateOnly.MaxValue);
        static bool Sets<T>(T[] x, T[] y) => x.Length == 0 || y.Length == 0 || x.Intersect(y).Any();
        long[] Partners(CommissionScope s) => s.PartnerIds.Length == 0 && s.DistributionContractIds.Length == 0
            ? []
            : s.PartnerIds.Concat(s.DistributionContractIds.Select(c => contractPartner.TryGetValue(c, out var pid) ? pid : -c)).Distinct().ToArray();
        return Dates(a.Row, b.Row) && Sets(a.Scope.ProjectIds, b.Scope.ProjectIds) && Sets(a.Scope.PropertyTypes, b.Scope.PropertyTypes)
               && Sets(Partners(a.Scope), Partners(b.Scope));
    }

}
