using System.Data;
using System.Text.Json;
using LandBase.Modules.Collection.Contracts;
using LandBase.Modules.Contract.Contracts;
using LandBase.Modules.Project.Contracts;
using LandBase.Modules.Sales.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Modules.Collection;

public sealed record PenaltyPreviewLine(long InstallmentId, short SeqNo, string InstallmentName, string Component, DateOnly? DueDate, decimal Principal,
    long? PolicyId, string? PolicyName, int? PolicyVersion, string Outcome, DateOnly? AccrualFrom, int AccrualDays, decimal OverdueAtEnd, decimal Uncapped,
    decimal Cumulative, bool CapApplied, decimal PreviouslyAssessed, decimal NewAmount, DateOnly? PeriodFrom, IReadOnlyList<PenaltySegment> Segments,
    decimal InterestAmount = 0m, decimal ContractPenaltyAmount = 0m, bool LegalCapApplied = false, decimal BasisFactor = 1m);

/// <summary>"Tính thử" for one transaction up to <see cref="AsOf"/>: nothing is stored. <see cref="TrialPolicyId"/>: computed with that (possibly
/// unapproved) policy instead of the approved ones – a simulation only, never usable for a notice.</summary>
public sealed record PenaltyPreviewDto(long TransactionId, string? TransactionNo, DateOnly AsOf, long? TrialPolicyId, decimal TotalCumulative, decimal TotalNew,
    IReadOnlyList<PenaltyPreviewLine> Lines);

public sealed record PenaltyNoticeRunRequest(long? ProjectId, long? TransactionId, DateOnly? PeriodTo);
public sealed record PenaltyNoticeRunSkip(long TransactionId, string? TransactionNo, string Reason);
public sealed record PenaltyNoticeRunResult(DateOnly PeriodTo, IReadOnlyList<PenaltyNoticeDto> Created, IReadOnlyList<PenaltyNoticeRunSkip> Skipped);

public sealed record PenaltyNoticeLineDto(long Id, long InstallmentId, short SeqNo, string InstallmentName, long PolicyId, DateOnly PeriodFrom, DateOnly PeriodTo,
    int AccrualDays, decimal OverdueAtPeriodEnd, decimal CumulativeAmount, decimal PreviouslyAssessed, decimal Amount, bool CapApplied, string DetailJson);
public sealed record PenaltyNoticeDto(long Id, string NoticeNo, long LegalEntityId, long TransactionId, string? TransactionNo, long ProjectId, DateOnly PeriodTo,
    decimal TotalAmount, int LineCount, string Status, long? CreatedBy, DateTime CreatedAt, long? ApprovedBy, DateTime? ApprovedAt, long? IssuedBy,
    DateTime? IssuedAt, string? WaiveFromStatus, long? WaiveRequestedBy, DateTime? WaiveRequestedAt, string? WaiveReason, long? WaiveApprovedBy,
    DateTime? WaiveApprovedAt, string? CancelReason, IReadOnlyList<PenaltyNoticeLineDto> Lines, decimal WaivedAmount = 0m, decimal? WaiveRequestAmount = null)
{
    /// <summary>What the customer still owes on this notice after (partial) waivers.</summary>
    public decimal OutstandingAmount => TotalAmount - WaivedAmount;
}
/// <param name="Amount">Waiver request: the amount to waive (whole đồng, ≤ what is still not waived); null = everything left (ADR-095).</param>
public sealed record PenaltyNoticeReason(string? Reason, decimal? Amount = null);

/// <summary>
/// Late-payment penalty calculation and notices (ADR-082). A notice is created only when a person runs "Lập thông báo phạt" for a period; it is a
/// document for the customer, NOT a receivable: the installments, their balances and the ledger are never touched (posting is a later decision,
/// BQ-18). A contract schedule that carries the penalty policy of its payment method (copied at signing, ADR-089) uses that policy for all its
/// installments; otherwise each installment uses the approved policy of its legal entity (a project policy before an entity-wide one) in effect on the first day
/// after its due date, so a later policy never re-prices days already running. A notice line charges the capped cumulative accrual up to the
/// period end minus what earlier notices of the installment already assessed (issued, waived or still open), so a day is never charged twice.
/// DRAFT → APPROVED (another person) → ISSUED; DRAFT → CANCELLED; APPROVED / ISSUED → WAIVE_PENDING (reason) → WAIVED (another person) or back.
/// </summary>
public sealed class PenaltyNoticeService(IDbSession db, ICurrentUser me, IPermissionChecker permissions, IProjectAccess access,
    ISalesTransactionDirectory deals, IContractDirectory contracts, IAuditLog audit, IClock clock, IBusinessRules rules, ILegalLimits limits) : RepositoryBase(db)
{
    public const string Entity = "col.PenaltyNotice";
    private static readonly string[] Open = ["DRAFT", "APPROVED", "WAIVE_PENDING"];
    private static readonly string[] Assessed = ["DRAFT", "APPROVED", "ISSUED", "WAIVE_PENDING", "WAIVED"];

    private sealed record InstallmentRow(long Id, long LegalEntityId, long ProjectId, long TransactionId, long? ContractId, short SeqNo, string InstallmentName,
        string Component, DateOnly? DueDate, short GraceDays, decimal AmountDue, decimal AmountWaived, long ScheduleId, long PolicyScheduleId,
        DateOnly? SupersededOn, decimal PrincipalExVat, decimal VatAmount);
    private sealed record PaymentRow(long InstallmentId, DateOnly Date, decimal Amount);
    private sealed record AssessedRow(long InstallmentId, decimal Amount, DateOnly LastTo);

    // ------------------------------------------------------------------------------------------------------------------ calculation

    public async Task<PenaltyPreviewDto> PreviewAsync(long transactionId, DateOnly? asOf, long? trialPolicyId, CancellationToken ct = default)
    {
        permissions.Ensure(CollectionPermissions.PenaltyView);
        var deal = await DealAsync(transactionId, CollectionPermissions.PenaltyView, ct);
        var day = asOf ?? clock.BusinessToday;
        PenaltyPolicyDto? trial = null;
        if (trialPolicyId is { } pid)
        {
            trial = await FirstAsync<PenaltyPolicyDto>($"{PenaltyPolicyService.Select} WHERE Id = @pid AND IsDeleted = 0;", new { pid });
            if (trial is null || trial.LegalEntityId != deal.LegalEntityId || trial.ProjectId is { } p && p != deal.ProjectId)
                throw ValidationException.For("policyId", "Chính sách không thuộc pháp nhân / dự án của giao dịch.");
        }
        var lines = await CalculateAsync(transactionId, day, trial, ct);
        return new PenaltyPreviewDto(transactionId, deal.TransactionNo, day, trialPolicyId, lines.Sum(l => l.Cumulative), lines.Sum(l => l.NewAmount), lines);
    }

    private async Task<List<PenaltyPreviewLine>> CalculateAsync(long transactionId, DateOnly asOf, PenaltyPolicyDto? trial, CancellationToken ct)
    {
        var installments = (await QueryAsync<InstallmentRow>("""
            SELECT i.Id, i.LegalEntityId, i.ProjectId, i.TransactionId, s.ContractId, i.SeqNo, i.InstallmentName, i.Component, i.DueDate, i.GraceDays,
                   i.AmountDue, i.AmountWaived, i.ScheduleId, ISNULL(i.PenaltyScheduleId, i.ScheduleId) AS PolicyScheduleId, i.SupersededOn,
                   i.PrincipalExVat, i.VatAmount
            FROM col.Installment i JOIN col.PaymentSchedule s ON s.Id = i.ScheduleId
            WHERE i.TransactionId = @transactionId AND i.IsDeleted = 0 AND s.IsDeleted = 0 AND (s.IsCurrent = 1 OR i.Status = 'SUPERSEDED')
              AND i.Status NOT IN ('CANCELLED', 'WAIVED') AND i.Component <> 'LATE_INTEREST'
            ORDER BY CASE WHEN i.DueDate IS NULL THEN 1 ELSE 0 END, i.DueDate, i.SeqNo;
            """, new { transactionId })).ToList();
        if (installments.Count == 0) return [];
        var ids = installments.Select(i => i.Id).ToArray();
        var payments = (await QueryAsync<PaymentRow>("""
            SELECT a.InstallmentId, r.ReceivedDate AS Date, SUM(a.Amount) AS Amount
            FROM col.InstallmentAllocation a JOIN pay.ReceiptVoucher r ON r.Id = a.ReceiptVoucherId
            WHERE a.InstallmentId IN @ids
            GROUP BY a.InstallmentId, r.ReceivedDate;
            """, new { ids })).ToLookup(p => p.InstallmentId);
        var assessed = (await QueryAsync<AssessedRow>("""
            SELECT l.InstallmentId, SUM(l.Amount) AS Amount, MAX(l.PeriodTo) AS LastTo
            FROM col.PenaltyNoticeLine l JOIN col.PenaltyNotice n ON n.Id = l.NoticeId
            WHERE l.InstallmentId IN @ids AND n.IsDeleted = 0 AND n.Status IN @Assessed
            GROUP BY l.InstallmentId;
            """, new { ids, Assessed })).ToDictionary(a => a.InstallmentId);
        var policies = trial is not null ? [trial] : (await QueryAsync<PenaltyPolicyDto>($"""
            {PenaltyPolicyService.Select}
            WHERE LegalEntityId = @le AND Status = 'APPROVED' AND IsDeleted = 0 AND (ProjectId IS NULL OR ProjectId = @project);
            """, new { le = installments[0].LegalEntityId, project = installments[0].ProjectId })).ToList();
        // ADR-089: the policy copied from the payment method when the contract was signed is what the contract agreed – it applies to every
        // installment of that schedule whatever later versions say (BQ-184: also once retired or expired); without it the general resolution
        // below (project, then legal entity) applies. ADR-090: after an amendment each installment keeps the policy of the schedule it was
        // created on (PolicyScheduleId) – the new policy applies to the amendment's installments only, from its effective date.
        var signedPolicies = new Dictionary<long, PenaltyPolicyDto?>();
        if (trial is null)
            foreach (var scheduleId in installments.Select(i => i.PolicyScheduleId).Distinct())
                signedPolicies[scheduleId] = await FirstAsync<PenaltyPolicyDto>($"""
                    {PenaltyPolicyService.Select}
                    WHERE IsDeleted = 0 AND Id = (SELECT PenaltyPolicyId FROM col.PaymentSchedule WHERE Id = @scheduleId);
                    """, new { scheduleId });

        var contractValues = new Dictionary<long, decimal?>();
        async Task<decimal?> ContractValueAsync(long? contractId)
        {
            if (contractId is not { } cid) return null;
            if (!contractValues.TryGetValue(cid, out var v))
                contractValues[cid] = v = (await contracts.GetAsync(cid, ct))?.ContractValueIncVat;
            return v;
        }

        // ADR-095 (BQ-175): business settings (basis, rounding) and the legal ceiling of late interest by effective date.
        var settings = LatePenaltySettings.From(await rules.ResolveAsync(LatePenaltySettings.RuleCode,
            new RuleScope(installments[0].LegalEntityId, installments[0].ProjectId), asOf, ct));
        var legalCaps = (await limits.OverlappingAsync(LegalLimitCodes.LateInterestAgreedMaxPctYear, DateOnly.MinValue, null, ct))
            .Select(l => new LegalCapPeriod(l.EffectiveFrom, l.EffectiveTo, l.ValuePct)).ToList();

        var remainingContractCap = new Dictionary<long, decimal>();   // per policy (PCT_OF_CONTRACT_VALUE): what is left of the contract-wide cap
        var lines = new List<PenaltyPreviewLine>();
        foreach (var i in installments)
        {
            var factor = settings.Factor(i.PrincipalExVat, i.VatAmount);
            var principal = (i.AmountDue - i.AmountWaived) * factor;
            var prev = assessed.GetValueOrDefault(i.Id);
            var prevAmount = prev?.Amount ?? 0m;
            PenaltyPreviewLine Line(string outcome, PenaltyPolicyDto? p = null, PenaltyAccrual? a = null, decimal cumulative = 0m, bool capped = false,
                decimal interest = 0m, decimal penalty = 0m) =>
                new(i.Id, i.SeqNo, i.InstallmentName, i.Component, i.DueDate, principal, p?.Id, p?.PolicyName, p?.VersionNo, outcome, a?.AccrualStart,
                    a?.Days ?? 0, a?.OverdueAtEnd ?? 0m, Math.Round(a?.Uncapped ?? 0m, 4), cumulative, capped, prevAmount,
                    Math.Max(0m, cumulative - prevAmount), a?.AccrualStart is null ? null : prev is null ? a.AccrualStart : prev.LastTo.AddDays(1),
                    a?.Segments ?? [], interest, penalty, a?.LegalCapApplied ?? false, factor);
            if (i.DueDate is not { } due) { lines.Add(Line("NO_DUE_DATE")); continue; }
            var firstDay = due.AddDays(1);
            var policy = trial ?? signedPolicies.GetValueOrDefault(i.PolicyScheduleId) ?? policies
                .Where(p => p.EffectiveFrom <= firstDay && (p.EffectiveTo is null || p.EffectiveTo >= firstDay))
                .OrderByDescending(p => p.ProjectId is not null).ThenByDescending(p => p.VersionNo).FirstOrDefault();
            if (policy is null) { lines.Add(Line("NO_POLICY")); continue; }
            if (!policy.Components.Split(',').Contains(i.Component)) { lines.Add(Line("COMPONENT_EXCLUDED", policy)); continue; }
            var terms = new PenaltyTerms(policy.RateType, policy.RatePct, policy.FixedAmountPerDay,
                policy.GraceSource == "INSTALLMENT" ? i.GraceDays : policy.GraceDays, policy.StartRule, policy.CapBasis, policy.CapPct, legalCaps);
            // ADR-090: a superseded installment accrues until the day before the amendment took effect – its unpaid part is owed (and, if late,
            // penalised under the new terms) through the amendment's installments from then on. What accrued before stays.
            var until = i.SupersededOn is { } so && so.AddDays(-1) < asOf ? so.AddDays(-1) : asOf;
            var accrual = PenaltyCalculator.Accrue(terms, due, principal, payments[i.Id].Select(p => new PenaltyPayment(p.Date, p.Amount * factor)), until);
            if (accrual.AccrualStart is null) { lines.Add(Line(until <= accrual.GraceEnd ? "IN_GRACE" : "NOT_OVERDUE", policy, accrual)); continue; }

            var exact = settings.Round(accrual.Uncapped);
            // ADR-095: one-time contract penalty on what was still unpaid when the grace ended (never capped by the late-interest cap).
            var penalty = policy.ContractPenaltyPct is { } cpp ? settings.Round(accrual.OverdueAtGraceEnd * cpp / 100m) : 0m;
            decimal cumulative;
            var capped = false;
            if (terms.CapBasis == "PCT_OF_CONTRACT_VALUE")
            {
                var value = await ContractValueAsync(i.ContractId);
                if (value is null) { lines.Add(Line("CAP_BASIS_MISSING", policy, accrual)); continue; }
                if (!remainingContractCap.TryGetValue(policy.Id, out var left)) left = PenaltyCalculator.Cap(terms, 0m, value)!.Value;
                cumulative = Math.Min(exact, left);
                capped = cumulative < exact;
                remainingContractCap[policy.Id] = left - cumulative;
            }
            else if (PenaltyCalculator.Cap(terms, accrual.MaxOverdue, null) is { } cap)
            {
                cumulative = Math.Min(exact, cap);
                capped = cumulative < exact;
            }
            else cumulative = exact;
            lines.Add(Line("CALCULATED", policy, accrual, cumulative + penalty, capped, cumulative, penalty));
        }
        return lines;
    }

    // ------------------------------------------------------------------------------------------------------------------ notices

    /// <summary>"Lập thông báo phạt": one DRAFT notice per transaction with something new to charge up to the period end. A transaction with an open
    /// notice (draft / approved / waiver pending) is skipped – finish that one first.</summary>
    public async Task<PenaltyNoticeRunResult> RunAsync(PenaltyNoticeRunRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(CollectionPermissions.PenaltyNoticeManage);
        var periodTo = r.PeriodTo ?? clock.BusinessToday;
        if (periodTo > clock.BusinessToday) throw ValidationException.For("periodTo", "Kỳ tính không được sau ngày hôm nay.");
        if (r.ProjectId is null && r.TransactionId is null) throw ValidationException.For("projectId", "Chọn dự án hoặc giao dịch.");
        var scope = await access.ForPermissionAsync(CollectionPermissions.PenaltyNoticeManage, ct);
        if (r.ProjectId is { } pid && !scope.Allows(pid)) throw new NotFoundException("Dự án", pid);
        var txIds = r.TransactionId is { } one ? [one] : (await QueryAsync<long>("""
            SELECT DISTINCT i.TransactionId FROM col.Installment i JOIN col.PaymentSchedule s ON s.Id = i.ScheduleId
            WHERE i.ProjectId = @ProjectId AND i.IsDeleted = 0 AND (s.IsCurrent = 1 OR i.Status = 'SUPERSEDED') AND s.IsDeleted = 0 AND i.DueDate < @periodTo
              AND i.Status NOT IN ('CANCELLED', 'WAIVED') AND i.Component <> 'LATE_INTEREST';
            """, new { r.ProjectId, periodTo })).ToList();
        var created = new List<long>();
        var skipped = new List<PenaltyNoticeRunSkip>();
        foreach (var tx in txIds)
        {
            var deal = await DealAsync(tx, CollectionPermissions.PenaltyNoticeManage, ct);
            if (r.ProjectId is { } p && deal.ProjectId != p) throw ValidationException.For("transactionId", "Giao dịch không thuộc dự án đã chọn.");
            var id = await Db.InTransactionAsync(async () =>
            {
                await LockAsync(tx);
                if (await ScalarAsync<int>("SELECT COUNT(*) FROM col.PenaltyNotice WHERE TransactionId = @tx AND IsDeleted = 0 AND Status IN @Open",
                        new { tx, Open }) > 0)
                {
                    skipped.Add(new(tx, deal.TransactionNo, "OPEN_NOTICE"));
                    return (long?)null;
                }
                var lines = (await CalculateAsync(tx, periodTo, null, ct)).Where(l => l.Outcome == "CALCULATED" && l.NewAmount > 0).ToList();
                if (lines.Count == 0)
                {
                    skipped.Add(new(tx, deal.TransactionNo, "NOTHING_TO_CHARGE"));
                    return null;
                }
                var no = $"TBP{await ScalarAsync<long>("SELECT NEXT VALUE FOR col.PenaltyNoticeNo;"):00000000}";
                var total = lines.Sum(l => l.NewAmount);
                var noticeId = await ScalarAsync<long>("""
                    DECLARE @ids TABLE (Id bigint);
                    INSERT INTO col.PenaltyNotice (TenantId, LegalEntityId, NoticeNo, TransactionId, ProjectId, PeriodTo, TotalAmount, LineCount, Status, CreatedBy)
                    OUTPUT inserted.Id INTO @ids VALUES (@TenantId, @LegalEntityId, @no, @tx, @ProjectId, @periodTo, @total, @count, 'DRAFT', @UserId);
                    SELECT Id FROM @ids;
                    """, new { me.TenantId, deal.LegalEntityId, no, tx, deal.ProjectId, periodTo, total, count = lines.Count, me.UserId });
                foreach (var l in lines)
                    await ExecAsync("""
                        INSERT INTO col.PenaltyNoticeLine (TenantId, NoticeId, InstallmentId, PolicyId, PeriodFrom, PeriodTo, AccrualDays, OverdueAtPeriodEnd,
                            CumulativeAmount, PreviouslyAssessed, Amount, CapApplied, DetailJson, CreatedBy)
                        VALUES (@TenantId, @noticeId, @InstallmentId, @PolicyId, @PeriodFrom, @periodTo, @AccrualDays, @OverdueAtEnd, @Cumulative,
                            @PreviouslyAssessed, @NewAmount, @CapApplied, @detail, @UserId);
                        """, new { me.TenantId, noticeId, l.InstallmentId, l.PolicyId, l.PeriodFrom, periodTo, l.AccrualDays, l.OverdueAtEnd, l.Cumulative,
                            l.PreviouslyAssessed, l.NewAmount, l.CapApplied, me.UserId,
                            detail = JsonSerializer.Serialize(new { l.AccrualFrom, l.Uncapped, l.Segments, l.InterestAmount, l.ContractPenaltyAmount,
                                l.LegalCapApplied, l.BasisFactor }, JsonOptions) });
                await audit.WriteAsync("CREATE", Entity, noticeId, after: new { no, tx, periodTo, total, lines = lines.Count }, legalEntityId: deal.LegalEntityId, ct: ct);
                return noticeId;
            }, IsolationLevel.ReadCommitted, ct);
            if (id is { } nid) created.Add(nid);
        }
        var notices = new List<PenaltyNoticeDto>();
        foreach (var id in created) notices.Add(await GetAsync(id, ct));
        return new PenaltyNoticeRunResult(periodTo, notices, skipped);
    }

    public async Task<IReadOnlyList<PenaltyNoticeDto>> ListAsync(long? projectId, long? transactionId, string? status, CancellationToken ct = default)
    {
        permissions.Ensure(CollectionPermissions.PenaltyView);
        var scope = await access.ForPermissionAsync(CollectionPermissions.PenaltyView, ct);
        var ids = (await QueryAsync<long>("""
            SELECT TOP (500) Id FROM col.PenaltyNotice
            WHERE IsDeleted = 0 AND (@projectId IS NULL OR ProjectId = @projectId) AND (@transactionId IS NULL OR TransactionId = @transactionId)
              AND (@status IS NULL OR Status = @status) AND (@all = 1 OR ProjectId IN @projectIds)
            ORDER BY Id DESC;
            """, new { projectId, transactionId, status = Input.OptionalOneOf(status, "status", ["DRAFT", "APPROVED", "ISSUED", "WAIVE_PENDING", "WAIVED", "CANCELLED"]),
                all = scope.All, projectIds = scope.ProjectIds.DefaultIfEmpty(-1).ToArray() })).ToList();
        return await LoadManyAsync(ids, ct);
    }

    public async Task<PenaltyNoticeDto> GetAsync(long id, CancellationToken ct = default)
    {
        permissions.Ensure(CollectionPermissions.PenaltyView);
        var n = (await LoadManyAsync([id], ct)).SingleOrDefault();
        if (n is null || !(await access.ForPermissionAsync(CollectionPermissions.PenaltyView, ct)).Allows(n.ProjectId)) throw new NotFoundException("Thông báo phạt", id);
        return n;
    }

    /// <summary>DRAFT → APPROVED by someone other than the person who prepared it.</summary>
    public async Task<PenaltyNoticeDto> ApproveAsync(long id, CancellationToken ct = default)
    {
        permissions.Ensure(CollectionPermissions.PenaltyNoticeApprove);
        var n = await ForActionAsync(id, CollectionPermissions.PenaltyNoticeApprove, ct);
        if (n.CreatedBy == me.UserId) throw new BusinessRuleException("COL_PENALTY_SELF_APPROVAL", "Người duyệt thông báo phạt phải khác người lập.");
        return await MoveAsync(n, "APPROVE", "DRAFT", """
            UPDATE col.PenaltyNotice SET Status = 'APPROVED', ApprovedBy = @UserId, ApprovedAt = SYSUTCDATETIME(), UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
            WHERE Id = @Id AND Status = 'DRAFT' AND IsDeleted = 0;
            """, null, ct);
    }

    /// <summary>APPROVED → ISSUED: the notice is sent / handed to the customer (and shown in the customer portal). No money moves.</summary>
    public async Task<PenaltyNoticeDto> IssueAsync(long id, CancellationToken ct = default)
    {
        permissions.Ensure(CollectionPermissions.PenaltyNoticeManage);
        var n = await ForActionAsync(id, CollectionPermissions.PenaltyNoticeManage, ct);
        return await MoveAsync(n, "ISSUE", "APPROVED", """
            UPDATE col.PenaltyNotice SET Status = 'ISSUED', IssuedBy = @UserId, IssuedAt = SYSUTCDATETIME(), UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
            WHERE Id = @Id AND Status = 'APPROVED' AND IsDeleted = 0;
            """, null, ct);
    }

    public async Task<PenaltyNoticeDto> CancelAsync(long id, PenaltyNoticeReason r, CancellationToken ct = default)
    {
        permissions.Ensure(CollectionPermissions.PenaltyNoticeManage);
        var reason = Input.Reason(r.Reason);
        var n = await ForActionAsync(id, CollectionPermissions.PenaltyNoticeManage, ct);
        return await MoveAsync(n, "CANCEL", "DRAFT", """
            UPDATE col.PenaltyNotice SET Status = 'CANCELLED', CancelReason = @reason, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
            WHERE Id = @Id AND Status = 'DRAFT' AND IsDeleted = 0;
            """, reason, ct);
    }

    /// <summary>APPROVED / ISSUED → WAIVE_PENDING with a reason and the amount to waive (ADR-095: part of it, or – by default – everything not
    /// waived yet); another person decides (<see cref="DecideWaiverAsync"/>).</summary>
    public async Task<PenaltyNoticeDto> RequestWaiverAsync(long id, PenaltyNoticeReason r, CancellationToken ct = default)
    {
        permissions.Ensure(CollectionPermissions.PenaltyNoticeManage);
        var reason = Input.Reason(r.Reason);
        var n = await ForActionAsync(id, CollectionPermissions.PenaltyNoticeManage, ct);
        if (n.Status is not ("APPROVED" or "ISSUED"))
            throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ đề nghị miễn phạt cho thông báo đã duyệt hoặc đã phát hành (bản nháp thì hủy).");
        var left = n.TotalAmount - n.WaivedAmount;
        var amount = r.Amount ?? left;
        if (amount <= 0 || amount != decimal.Round(amount) || amount > left)
            throw ValidationException.For("amount", $"Số tiền miễn là số đồng nguyên, lớn hơn 0 và không quá số chưa miễn ({left:#,0} đồng).");
        return await MoveAsync(n, "WAIVE_REQUEST", n.Status, """
            UPDATE col.PenaltyNotice SET Status = 'WAIVE_PENDING', WaiveFromStatus = Status, WaiveRequestedBy = @UserId, WaiveRequestedAt = SYSUTCDATETIME(),
                   WaiveReason = @reason, WaiveRequestAmount = @amount, WaiveApprovedBy = NULL, WaiveApprovedAt = NULL, UpdatedAt = SYSUTCDATETIME(),
                   UpdatedBy = @UserId
            WHERE Id = @Id AND Status IN ('APPROVED', 'ISSUED') AND IsDeleted = 0 AND WaivedAmount + @amount <= TotalAmount;
            """, reason, ct, amount);
    }

    /// <summary>WAIVE_PENDING → WAIVED (approve) or back to the previous status (reject, with a reason). Not the person who asked.</summary>
    public async Task<PenaltyNoticeDto> DecideWaiverAsync(long id, bool approve, PenaltyNoticeReason r, CancellationToken ct = default)
    {
        permissions.Ensure(CollectionPermissions.PenaltyWaiveApprove);
        var n = await ForActionAsync(id, CollectionPermissions.PenaltyWaiveApprove, ct);
        if (n.Status != "WAIVE_PENDING") throw new BusinessRuleException("INVALID_TRANSITION", "Thông báo không chờ duyệt miễn phạt.");
        if (n.WaiveRequestedBy == me.UserId) throw new BusinessRuleException("COL_PENALTY_SELF_APPROVAL", "Người duyệt miễn phạt phải khác người đề nghị.");
        var requested = n.WaiveRequestAmount ?? n.TotalAmount - n.WaivedAmount;
        if (approve && n.WaivedAmount + requested >= n.TotalAmount)
            return await MoveAsync(n, "WAIVE", "WAIVE_PENDING", """
                UPDATE col.PenaltyNotice SET Status = 'WAIVED', WaivedAmount = TotalAmount, WaiveRequestAmount = NULL, WaiveApprovedBy = @UserId,
                       WaiveApprovedAt = SYSUTCDATETIME(), UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                WHERE Id = @Id AND Status = 'WAIVE_PENDING' AND IsDeleted = 0;
                """, null, ct, requested);
        if (approve)   // ADR-095: partial waiver – the notice goes back to its status with the waived part recorded
            return await MoveAsync(n, "WAIVE_PARTIAL", "WAIVE_PENDING", """
                UPDATE col.PenaltyNotice SET Status = WaiveFromStatus, WaiveFromStatus = NULL, WaivedAmount = WaivedAmount + WaiveRequestAmount,
                       WaiveRequestAmount = NULL, WaiveApprovedBy = @UserId, WaiveApprovedAt = SYSUTCDATETIME(), UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                WHERE Id = @Id AND Status = 'WAIVE_PENDING' AND IsDeleted = 0 AND WaiveRequestAmount = @amount;
                """, null, ct, requested);
        var reason = Input.Reason(r.Reason);
        return await MoveAsync(n, "WAIVE_REJECT", "WAIVE_PENDING", """
            UPDATE col.PenaltyNotice SET Status = WaiveFromStatus, WaiveFromStatus = NULL, WaiveRequestedBy = NULL, WaiveRequestedAt = NULL,
                   WaiveReason = CASE WHEN WaivedAmount > 0 THEN WaiveReason END, WaiveRequestAmount = NULL, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
            WHERE Id = @Id AND Status = 'WAIVE_PENDING' AND IsDeleted = 0;
            """, reason, ct, requested);
    }

    // ------------------------------------------------------------------------------------------------------------------ helpers

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private async Task<PenaltyNoticeDto> MoveAsync(PenaltyNoticeDto n, string action, string expected, string sql, string? reason, CancellationToken ct,
        decimal? amount = null)
    {
        if (n.Status != expected) throw new BusinessRuleException("INVALID_TRANSITION", "Trạng thái thông báo phạt không cho phép thao tác này.");
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync(sql, new { n.Id, me.UserId, reason, amount }) == 0)
                throw new BusinessRuleException("INVALID_TRANSITION", "Trạng thái thông báo phạt không cho phép thao tác này.");
            await audit.WriteAsync(action, Entity, n.Id, before: new { n.Status, n.WaivedAmount }, after: new { action, reason, amount },
                legalEntityId: n.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(n.Id, ct);
    }

    private async Task<PenaltyNoticeDto> ForActionAsync(long id, string permission, CancellationToken ct)
    {
        var n = (await LoadManyAsync([id], ct)).SingleOrDefault();
        if (n is null || !(await access.ForPermissionAsync(permission, ct)).Allows(n.ProjectId)) throw new NotFoundException("Thông báo phạt", id);
        return n;
    }

    private sealed record NoticeRow(long Id, string NoticeNo, long LegalEntityId, long TransactionId, long ProjectId, DateOnly PeriodTo, decimal TotalAmount,
        int LineCount, string Status, long? CreatedBy, DateTime CreatedAt, long? ApprovedBy, DateTime? ApprovedAt, long? IssuedBy, DateTime? IssuedAt,
        string? WaiveFromStatus, long? WaiveRequestedBy, DateTime? WaiveRequestedAt, string? WaiveReason, long? WaiveApprovedBy, DateTime? WaiveApprovedAt,
        string? CancelReason, decimal WaivedAmount, decimal? WaiveRequestAmount);
    private sealed record LineRow(long Id, long NoticeId, long InstallmentId, short SeqNo, string InstallmentName, long PolicyId, DateOnly PeriodFrom,
        DateOnly PeriodTo, int AccrualDays, decimal OverdueAtPeriodEnd, decimal CumulativeAmount, decimal PreviouslyAssessed, decimal Amount, bool CapApplied,
        string DetailJson);

    private async Task<List<PenaltyNoticeDto>> LoadManyAsync(IReadOnlyCollection<long> ids, CancellationToken ct)
    {
        if (ids.Count == 0) return [];
        var heads = (await QueryAsync<NoticeRow>("""
            SELECT Id, NoticeNo, LegalEntityId, TransactionId, ProjectId, PeriodTo, TotalAmount, LineCount, Status, CreatedBy, CreatedAt, ApprovedBy, ApprovedAt,
                   IssuedBy, IssuedAt, WaiveFromStatus, WaiveRequestedBy, WaiveRequestedAt, WaiveReason, WaiveApprovedBy, WaiveApprovedAt, CancelReason,
                   WaivedAmount, WaiveRequestAmount
            FROM col.PenaltyNotice WHERE Id IN @ids AND IsDeleted = 0;
            """, new { ids })).ToList();
        var lines = (await QueryAsync<LineRow>("""
            SELECT l.Id, l.NoticeId, l.InstallmentId, i.SeqNo, i.InstallmentName, l.PolicyId, l.PeriodFrom, l.PeriodTo, l.AccrualDays, l.OverdueAtPeriodEnd,
                   l.CumulativeAmount, l.PreviouslyAssessed, l.Amount, l.CapApplied, l.DetailJson
            FROM col.PenaltyNoticeLine l JOIN col.Installment i ON i.Id = l.InstallmentId
            WHERE l.NoticeId IN @ids ORDER BY i.SeqNo;
            """, new { ids })).ToList();
        var numbers = await deals.NumbersAsync(heads.Select(h => h.TransactionId).Distinct().ToList(), ct);
        return heads.OrderByDescending(h => h.Id).Select(h => new PenaltyNoticeDto(h.Id, h.NoticeNo, h.LegalEntityId, h.TransactionId,
            numbers.GetValueOrDefault(h.TransactionId), h.ProjectId, h.PeriodTo, h.TotalAmount, h.LineCount, h.Status, h.CreatedBy, h.CreatedAt, h.ApprovedBy,
            h.ApprovedAt, h.IssuedBy, h.IssuedAt, h.WaiveFromStatus, h.WaiveRequestedBy, h.WaiveRequestedAt, h.WaiveReason, h.WaiveApprovedBy, h.WaiveApprovedAt,
            h.CancelReason, lines.Where(l => l.NoticeId == h.Id).Select(l => new PenaltyNoticeLineDto(l.Id, l.InstallmentId, l.SeqNo, l.InstallmentName,
                l.PolicyId, l.PeriodFrom, l.PeriodTo, l.AccrualDays, l.OverdueAtPeriodEnd, l.CumulativeAmount, l.PreviouslyAssessed, l.Amount, l.CapApplied,
                l.DetailJson)).ToList(), h.WaivedAmount, h.WaiveRequestAmount)).ToList();
    }

    private async Task<(long LegalEntityId, long ProjectId, string TransactionNo)> DealAsync(long transactionId, string permission, CancellationToken ct)
    {
        var deal = await deals.GetAsync(transactionId, ct);
        if (deal is null || !(await access.ForPermissionAsync(permission, ct)).Allows(deal.ProjectId)) throw new NotFoundException("Giao dịch", transactionId);
        return (deal.LegalEntityId, deal.ProjectId, deal.TransactionNo);
    }

    /// <summary>Serialises notice runs per transaction so two runs cannot charge the same days twice.</summary>
    private Task LockAsync(long transactionId) =>
        ExecAsync("""
            DECLARE @r int;
            EXEC @r = sys.sp_getapplock @Resource = @res, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 10000;
            IF @r < 0 THROW 51454, 'COL_PENALTY_LOCK_TIMEOUT', 1;
            """, new { res = $"col-penalty:{me.TenantId}:{transactionId}" });
}
