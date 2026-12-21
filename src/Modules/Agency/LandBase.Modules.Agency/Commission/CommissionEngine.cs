using System.Text.Json;
using LandBase.Modules.Sales.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Modules.Agency.Commission;

public sealed record RecalcIssue(long TransactionId, string TransactionNo, string Code, string Message);
public sealed record RecalcResult(int Partners, int Deals, int Created, int Updated, int Reversed, IReadOnlyList<RecalcIssue> Issues);

/// <summary>A loaded policy version with its parsed configuration.</summary>
internal sealed record LoadedPolicy(CommissionPolicyRow Row, CommissionScope Scope, CommissionRules Rules, IReadOnlyList<CommissionStage> Stages)
{
    public static LoadedPolicy From(CommissionPolicyRow r) => new(r, CommissionConfig.ParseScope(r.ScopeJson), CommissionConfig.ParseRules(r.RulesJson),
        CommissionConfig.ParseStages(r.StagesJson));
}

/// <summary>
/// Commission recalculation (ADR-076). State-derived and idempotent: every run reads the deals as they are now (M09 milestones, M12 money) and
/// brings the lines of each partner to what the approved policies say, so running it twice changes nothing and a missed run is caught up by the next.
/// <list type="bullet">
/// <item>The policy of a deal is resolved once, on the date its price was fixed (accepted quotation), among ACTIVE versions whose scope matches
/// (highest version per code; highest priority wins; a tie is refused as AGY_COMMISSION_POLICY_AMBIGUOUS and the deal gets no line) – then pinned on
/// the lines: later versions do not re-price a deal already calculated.</item>
/// <item>One line per deal × stage: PENDING with the projected amount (updated freely) until the stage trigger happened, then EARNED on the trigger date
/// with its amount frozen. A later change (tier reached, cap) appends an ADJUSTMENT line (positive or negative) dated the business date.</item>
/// <item>Unit swap (SWAPPED_OUT → new transaction): not a cancellation. Lines earned on the old unit stay; its pending lines are reversed; for each
/// stage the new transaction earns its own amount minus what the chain already earned for the same stage (so nothing is paid twice; a cheaper unit
/// gives a negative adjustment).</item>
/// <item>Cancelled / terminated / expired deals: stages whose trigger happened before the close are earned first, pending lines are reversed, then the
/// clawback mode of the pinned policy: NONE keeps everything earned; REVERSE_UNEARNED reverses what is earned but not in a statement and claws back
/// (negative line) what is in an unpaid statement; REVERSE_ALL also claws back what was paid. The negative line goes into the next statement.</item>
/// </list>
/// ADR-095 (BQ-173), per AGY_COMMISSION_SETTINGS (default = the expert's recommendation):
/// <list type="bullet">
/// <item>The period volume that sets the tier counts the partner's deals of every version of the same policy code (POLICY_CODE); each deal is still
/// priced by the version pinned on it. A period's target bonus belongs to the highest version among the deals counted in it (no double bonus).</item>
/// <item>A period already covered by an APPROVED / PAID statement of the partner is closed: its tiers and bonuses are not recalculated (no adjustment).</item>
/// <item>A unit swap counts as one deal (the swapped-out transaction is out of the volume).</item>
/// </list>
/// Nothing here moves money or posts to the ledger.
/// </summary>
public sealed class CommissionEngine(IDbSession db, IAgencyDealSource source, IDataContextAccessor ctx, IAuditLog audit, IClock clock, IBusinessRules rules)
    : RepositoryBase(db)
{
    public const string Entity = "agy.CommissionLine";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly string[] Earned = ["EARNED", "IN_STATEMENT", "PAID"];

    /// <param name="from">With <paramref name="to"/>: only deals alive in the window (price fixed before its end, not closed before its start) and bonus
    /// periods overlapping it are written; volumes still use every deal of the partner.</param>
    public async Task<RecalcResult> RecalculateAsync(long? partnerId, DateOnly? from, DateOnly? to, CancellationToken ct = default)
    {
        if (from is not null && to is not null && to < from) throw ValidationException.For("to", "Đến ngày không trước từ ngày.");
        var deals = await source.DealsAsync(partnerId, ct);
        var policies = (await QueryAsync<CommissionPolicyRow>($"{CommissionPolicyService.Select} WHERE Status IN ('ACTIVE', 'RETIRED') AND IsDeleted = 0;"))
            .Select(LoadedPolicy.From).ToDictionary(p => p.Row.Id);
        var contracts = (await QueryAsync<(long Id, long PartnerId, long ProjectId)>("SELECT Id, PartnerId, ProjectId FROM agy.AgencyContract WHERE IsDeleted = 0;"))
            .ToDictionary(c => c.Id);
        var partners = deals.Select(d => d.Facts.AgencyPartnerId).Distinct().ToList();
        if (partnerId is { } only && !partners.Contains(only)) partners.Add(only);
        int created = 0, updated = 0, reversed = 0;
        var issues = new List<RecalcIssue>();
        foreach (var p in partners.Order())
        {
            var r = await Db.InTransactionAsync(() => PartnerAsync(p, deals.Where(d => d.Facts.AgencyPartnerId == p).ToList(), policies, contracts, from, to, ct),
                ct: ct);
            created += r.Created;
            updated += r.Updated;
            reversed += r.Reversed;
            issues.AddRange(r.Issues);
        }
        return new RecalcResult(partners.Count, deals.Count, created, updated, reversed, issues);
    }

    private sealed class Counters
    {
        public int Created, Updated, Reversed;
        /// <summary>Changes per legal entity of the lines touched, so the audit entry is scoped to that legal entity (A09 audit).</summary>
        public readonly Dictionary<long, (int Created, int Updated, int Reversed)> ByLegalEntity = [];
        public void Count(long legalEntityId, int created = 0, int updated = 0, int reversed = 0)
        {
            Created += created; Updated += updated; Reversed += reversed;
            var c = ByLegalEntity.GetValueOrDefault(legalEntityId);
            ByLegalEntity[legalEntityId] = (c.Created + created, c.Updated + updated, c.Reversed + reversed);
        }
    }

    private async Task<RecalcResult> PartnerAsync(long partnerId, List<AgencyDeal> deals, Dictionary<long, LoadedPolicy> policies,
        Dictionary<long, (long Id, long PartnerId, long ProjectId)> contracts, DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        // One recalculation per partner at a time.
        await ExecAsync("SELECT Id FROM agy.AgencyPartner WITH (UPDLOCK, HOLDLOCK) WHERE Id = @partnerId;", new { partnerId });
        var lines = (await QueryAsync<LineRow>($"{LineSelect} WHERE l.PartnerId = @partnerId AND l.IsDeleted = 0;", new { partnerId })).ToList();
        var today = clock.BusinessToday;
        var n = new Counters();
        var issues = new List<RecalcIssue>();
        var byId = deals.ToDictionary(d => d.Facts.TransactionId);

        IEnumerable<long> Chain(long tx)
        {
            var seen = new HashSet<long>();
            var cur = byId.TryGetValue(tx, out var d) ? d.Facts.SwappedFromTransactionId : null;
            while (cur is { } c && seen.Add(c))
            {
                yield return c;
                cur = byId.TryGetValue(c, out var x) ? x.Facts.SwappedFromTransactionId : null;
            }
        }

        // ---------------------------------------------------------------- resolve the policy of each deal
        var assigned = new Dictionary<long, LoadedPolicy>();
        foreach (var d in deals)
        {
            var f = d.Facts;
            var pinned = lines.Where(l => (l.TransactionId == f.TransactionId || Chain(f.TransactionId).Contains(l.TransactionId ?? -1)) && l.PolicyId is not null
                                          && l.LineType == "STAGE")
                .OrderByDescending(l => l.TransactionId == f.TransactionId).ThenByDescending(l => l.Id).Select(l => l.PolicyId!.Value).FirstOrDefault();
            if (pinned != 0 && policies.TryGetValue(pinned, out var pp)) { assigned[f.TransactionId] = pp; continue; }
            if (f.Status == "SWAPPED_OUT") continue;
            var date = clock.ToBusinessDate(f.PriceFixedAt!.Value);
            var (policy, ambiguous) = Resolve(policies.Values, f, d.PropertyType, date, contracts);
            if (ambiguous) issues.Add(new(f.TransactionId, f.TransactionNo, "AGY_COMMISSION_POLICY_AMBIGUOUS",
                "Nhiều chính sách hoa hồng cùng độ ưu tiên áp dụng cho giao dịch – sửa độ ưu tiên / phạm vi."));
            else if (policy is null) { if (f.IsActive) issues.Add(new(f.TransactionId, f.TransactionNo, "AGY_COMMISSION_NO_POLICY", "Không có chính sách hoa hồng áp dụng.")); }
            else assigned[f.TransactionId] = policy;
        }

        // ADR-095: settings and the closed periods (last period end of an approved / paid statement) per legal entity.
        var settings = new Dictionary<long, CommissionSettings>();
        var closedTo = new Dictionary<long, DateOnly?>();
        foreach (var le in assigned.Values.Select(p => p.Row.LegalEntityId).Distinct())
        {
            settings[le] = CommissionSettings.From(await rules.ResolveAsync(CommissionSettings.RuleCode, new RuleScope(le), today, ct));
            closedTo[le] = await FirstAsync<DateOnly?>("""
                SELECT MAX(PeriodTo) FROM agy.CommissionStatement
                WHERE PartnerId = @partnerId AND LegalEntityId = @le AND Status IN ('APPROVED', 'PAID') AND IsDeleted = 0;
                """, new { partnerId, le });
        }
        bool Closed(long le, DateOnly? periodEnd) => periodEnd is { } end && closedTo.GetValueOrDefault(le) is { } c && end <= c;

        bool InWindow(AgencyDealFacts f) => from is null || to is null
            || (clock.ToBusinessDate(f.PriceFixedAt!.Value) <= to && (f.ClosedAt is null || clock.ToBusinessDate(f.ClosedAt.Value) >= from));

        // ---------------------------------------------------------------- calculate per policy version and write stage lines
        foreach (var group in assigned.GroupBy(a => a.Value.Row.Id))
        {
            var policy = group.First().Value;
            var le = policy.Row.LegalEntityId;
            var byCode = settings[le].VolumeCountBy == CommissionSettings.ByCode;
            var mine = group.Select(g => g.Key).ToHashSet();
            // the volume: this version's deals, or (POLICY_CODE) the deals of every version of the code
            var peers = byCode
                ? assigned.Where(a => a.Value.Row.PolicyCode == policy.Row.PolicyCode && a.Value.Row.LegalEntityId == le).Select(a => a.Key).ToList()
                : mine.ToList();
            var groupDeals = peers.Select(k => byId[k]).Where(d => d.Facts.Status != "SWAPPED_OUT").ToList();
            var inputs = groupDeals.Select(d => new CommissionDeal(d.Facts.TransactionId, d.Facts.ProjectId, d.PropertyType, Price(d.Facts),
                d.Facts.IsActive ? CountDate(policy, d) : null)).ToList();
            var calc = CommissionCalculator.Calculate(policy.Rules, policy.Stages, inputs, today);
            foreach (var res in calc.Deals)
            {
                if (!mine.Contains(res.TransactionId)) continue;
                var d = byId[res.TransactionId];
                if (!InWindow(d.Facts)) continue;
                var periodEnd = d.Facts.IsActive && CountDate(policy, d) is { } cd ? CommissionCalculator.PeriodOf(policy.Rules.Period, cd)?.End : null;
                var periodClosed = Closed(le, periodEnd);
                var chain = Chain(d.Facts.TransactionId).ToHashSet();
                foreach (var stage in res.Stages)
                {
                    var trigger = TriggerDate(policy.Stages.Single(s => s.Key == stage.Key), d);
                    if (trigger is { } td && d.Facts.ClosedAt is { } closed && td > clock.ToBusinessDate(closed)) trigger = null;
                    var prior = lines.Where(l => l.TransactionId is { } t && chain.Contains(t) && l.StageKey == stage.Key && l.LineType is "STAGE" or "ADJUSTMENT"
                                                 && Earned.Contains(l.Status)).Sum(l => l.Amount);
                    var target = stage.Amount - prior;
                    var evidence = Evidence(policy, d, res, stage, prior, trigger);
                    await StageAsync(partnerId, policy, d.Facts, stage.Key, target, res.BaseAmount, trigger, evidence, lines, today, n, periodClosed);
                }
            }

            // fixed bonus per period
            foreach (var b in calc.Bonuses)
            {
                if (from is not null && to is not null && (b.PeriodEnd < from || b.PeriodStart > to)) continue;
                if (byCode)
                {
                    // one bonus per period for the code: owned by the highest version among the deals counted in the period
                    var owner = calc.Deals.Where(x => x.PeriodKey == b.PeriodKey).Select(x => assigned[x.TransactionId])
                        .MaxBy(p => p.Row.VersionNo)?.Row.Id ?? policy.Row.Id;
                    if (owner != policy.Row.Id)
                    {
                        var stale = lines.FirstOrDefault(l => l.LineKey == $"B:{policy.Row.Id}:{b.PeriodKey}:{b.Index}" && l.Status == "PENDING");
                        if (stale is not null) await ReverseAsync(stale, "Thưởng chỉ tiêu kỳ thuộc phiên bản chính sách mới hơn", n);
                        continue;
                    }
                }
                await BonusAsync(partnerId, policy, b, lines, today, n, Closed(le, b.PeriodEnd));
            }
        }

        // ---------------------------------------------------------------- closed deals: reverse pending lines, clawback
        foreach (var d in deals.Where(d => !d.Facts.IsActive && InWindow(d.Facts)))
        {
            var f = d.Facts;
            var closedOn = clock.ToBusinessDate(f.ClosedAt ?? clock.UtcNow);
            var own = lines.Where(l => l.TransactionId == f.TransactionId && l.LineType is "STAGE" or "ADJUSTMENT").ToList();
            if (f.Status == "SWAPPED_OUT")
            {
                foreach (var l in own.Where(l => l.Status == "PENDING")) await ReverseAsync(l, "Đổi căn: hoa hồng chuyển sang giao dịch căn mới", n);
                continue;
            }
            foreach (var l in own.Where(l => l.Status == "PENDING")) await ReverseAsync(l, "Giao dịch đã đóng trước khi đạt giai đoạn", n);
            if (!assigned.TryGetValue(f.TransactionId, out var policy)) continue;
            var mode = policy.Row.ClawbackMode;
            if (mode == "NONE") continue;
            var key = $"C:{f.TransactionId}";
            if (lines.Any(l => l.LineKey == key)) continue;
            var chain = Chain(f.TransactionId).Append(f.TransactionId).ToHashSet();
            var scope = lines.Where(l => l.TransactionId is { } t && chain.Contains(t) && l.LineType is "STAGE" or "ADJUSTMENT").ToList();
            foreach (var l in scope.Where(l => l.Status == "EARNED")) await ReverseAsync(l, $"Thu hồi hoa hồng ({mode}): giao dịch {f.Status}", n);
            var claw = scope.Where(l => l.Status == "IN_STATEMENT" || (mode == "REVERSE_ALL" && l.Status == "PAID")).ToList();
            var net = claw.Sum(l => l.Amount);
            if (net <= 0) continue;
            var ev = JsonSerializer.Serialize(new { clawbackMode = mode, transactionStatus = f.Status, closedOn, lines = claw.Select(l => new { l.Id, l.Status, l.Amount }) },
                Json);
            await InsertAsync(new NewLine(partnerId, f.LegalEntityId, policy.Row.Id, f.TransactionId, f.TransactionNo, f.ProjectId, f.PropertyId, "CLAWBACK", null,
                null, key, -net, null, "EARNED", closedOn, ev, $"Thu hồi hoa hồng ({mode}) do giao dịch {f.Status}"), lines, n);
        }

        // One entry per legal entity whose lines changed – never an entry without a legal entity (visible to every legal entity's auditors).
        foreach (var (le, c) in n.ByLegalEntity.Where(x => x.Value.Created + x.Value.Updated + x.Value.Reversed > 0))
            await audit.WriteAsync("RECALCULATE", Entity, null, after: new { partnerId, from, to, c.Created, c.Updated, c.Reversed, issues = issues.Count },
                legalEntityId: le, ct: ct);
        return new RecalcResult(1, deals.Count, n.Created, n.Updated, n.Reversed, issues);
    }

    private async Task StageAsync(long partnerId, LoadedPolicy policy, AgencyDealFacts f, string stageKey, decimal target, decimal baseAmount,
        DateOnly? trigger, string evidence, List<LineRow> lines, DateOnly today, Counters n, bool periodClosed = false)
    {
        var key = $"S:{f.TransactionId}:{stageKey}";
        var line = lines.FirstOrDefault(l => l.LineKey == key);
        if (line is null)
        {
            if (trigger is null && !f.IsActive) return;   // closed before the stage: nothing to project
            await InsertAsync(new NewLine(partnerId, f.LegalEntityId, policy.Row.Id, f.TransactionId, f.TransactionNo, f.ProjectId, f.PropertyId, "STAGE", stageKey,
                null, key, target, baseAmount, trigger is null ? "PENDING" : "EARNED", trigger, evidence, null), lines, n);
            return;
        }
        if (line.Status == "REVERSED") return;
        // A closed deal is out of the period volume: keep the amounts last calculated while it was alive (earn them if their stage came before the close,
        // the clawback below decides the rest) instead of recalculating them as a provisional deal.
        if (!f.IsActive) target = line.Amount;
        if (line.Status == "PENDING")
        {
            if (trigger is not null || line.Amount != target)
            {
                await ExecAsync("""
                    UPDATE agy.CommissionLine SET Amount = @target, BaseAmount = @baseAmount, Status = @status, EarnedOn = @trigger, EvidenceJson = @evidence,
                        UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @Id AND Status = 'PENDING';
                    """, new { target, baseAmount, status = trigger is null ? "PENDING" : "EARNED", trigger, evidence, ctx.Current.UserId, line.Id });
                lines[lines.IndexOf(line)] = line with { Amount = target, Status = trigger is null ? "PENDING" : "EARNED", EarnedOn = trigger };
                n.Count(line.LegalEntityId, updated: 1);
            }
            return;
        }
        if (!f.IsActive) return;
        if (periodClosed) return;   // ADR-095: the period is in an approved / paid statement – its tiers are not recalculated
        var earnedSum = lines.Where(l => l.TransactionId == f.TransactionId && l.StageKey == stageKey && l.LineType is "STAGE" or "ADJUSTMENT"
                                         && Earned.Contains(l.Status)).Sum(l => l.Amount);
        var delta = target - earnedSum;
        if (delta == 0) return;
        var no = lines.Count(l => l.LineKey.StartsWith($"A:{f.TransactionId}:{stageKey}:", StringComparison.Ordinal)) + 1;
        await InsertAsync(new NewLine(partnerId, f.LegalEntityId, policy.Row.Id, f.TransactionId, f.TransactionNo, f.ProjectId, f.PropertyId, "ADJUSTMENT", stageKey,
            null, $"A:{f.TransactionId}:{stageKey}:{no}", delta, baseAmount, "EARNED", today, evidence, "Tính lại: số đã ghi nhận khác số theo chính sách"), lines, n);
    }

    private async Task BonusAsync(long partnerId, LoadedPolicy policy, CommissionBonusResult b, List<LineRow> lines, DateOnly today, Counters n,
        bool periodClosed = false)
    {
        var key = $"B:{policy.Row.Id}:{b.PeriodKey}:{b.Index}";
        var ev = JsonSerializer.Serialize(new { policy = new { policy.Row.Id, policy.Row.PolicyCode, policy.Row.VersionNo }, bonus = b }, Json);
        var ended = today > b.PeriodEnd;
        var line = lines.FirstOrDefault(l => l.LineKey == key);
        if (line is null)
        {
            if (b.Amount <= 0) return;
            await InsertAsync(new NewLine(partnerId, policy.Row.LegalEntityId, policy.Row.Id, null, null, null, null, "BONUS", null, b.PeriodKey, key, b.Amount, null,
                ended ? "EARNED" : "PENDING", ended ? b.PeriodEnd : null, ev, $"Thưởng chỉ tiêu kỳ {b.PeriodKey}"), lines, n);
            return;
        }
        if (line.Status == "PENDING")
        {
            if (ended && b.Amount <= 0) { await ReverseAsync(line, "Không đạt chỉ tiêu khi hết kỳ", n); return; }
            if (!ended && line.Amount == b.Amount) return;
            if (!ended && b.Amount <= 0) { await ReverseAsync(line, "Không còn đạt chỉ tiêu", n); return; }
            await ExecAsync("""
                UPDATE agy.CommissionLine SET Amount = @Amount, Status = @status, EarnedOn = @earned, EvidenceJson = @ev, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                WHERE Id = @Id AND Status = 'PENDING';
                """, new { b.Amount, status = ended ? "EARNED" : "PENDING", earned = ended ? b.PeriodEnd : (DateOnly?)null, ev, ctx.Current.UserId, line.Id });
            lines[lines.IndexOf(line)] = line with { Amount = b.Amount, Status = ended ? "EARNED" : "PENDING" };
            n.Count(line.LegalEntityId, updated: 1);
            return;
        }
        if (!ended || periodClosed) return;   // ADR-095: no recalculation of a closed period
        var prefix = $"BA:{policy.Row.Id}:{b.PeriodKey}:{b.Index}:";
        var earnedSum = lines.Where(l => (l.LineKey == key || l.LineKey.StartsWith(prefix, StringComparison.Ordinal)) && Earned.Contains(l.Status)).Sum(l => l.Amount);
        var delta = b.Amount - earnedSum;
        if (delta == 0 || (delta < 0 && policy.Row.ClawbackMode == "NONE")) return;
        var no = lines.Count(l => l.LineKey.StartsWith(prefix, StringComparison.Ordinal)) + 1;
        await InsertAsync(new NewLine(partnerId, policy.Row.LegalEntityId, policy.Row.Id, null, null, null, null, "ADJUSTMENT", null, b.PeriodKey, $"{prefix}{no}", delta,
            null, "EARNED", today, ev, $"Tính lại thưởng chỉ tiêu kỳ {b.PeriodKey}"), lines, n);
    }

    private async Task ReverseAsync(LineRow l, string reason, Counters n)
    {
        if (await ExecAsync("""
                UPDATE agy.CommissionLine SET Status = 'REVERSED', ReversedAt = SYSUTCDATETIME(), ReverseReason = @reason, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                WHERE Id = @Id AND Status IN ('PENDING', 'EARNED');
                """, new { reason, ctx.Current.UserId, l.Id }) > 0)
            n.Count(l.LegalEntityId, reversed: 1);
    }

    private sealed record NewLine(long PartnerId, long LegalEntityId, long? PolicyId, long? TransactionId, string? TransactionNo, long? ProjectId, long? PropertyId,
        string LineType, string? StageKey, string? PeriodKey, string LineKey, decimal Amount, decimal? BaseAmount, string Status, DateOnly? EarnedOn,
        string EvidenceJson, string? Reason);

    private async Task InsertAsync(NewLine x, List<LineRow> lines, Counters n)
    {
        var id = await ScalarAsync<long>("""
            INSERT INTO agy.CommissionLine (TenantId, LegalEntityId, PartnerId, PolicyId, TransactionId, TransactionNo, ProjectId, PropertyId, LineType, StageKey,
                PeriodKey, LineKey, Amount, BaseAmount, Status, EarnedOn, EvidenceJson, Reason, CreatedBy)
            OUTPUT INSERTED.Id
            VALUES (@TenantId, @LegalEntityId, @PartnerId, @PolicyId, @TransactionId, @TransactionNo, @ProjectId, @PropertyId, @LineType, @StageKey, @PeriodKey,
                @LineKey, @Amount, @BaseAmount, @Status, @EarnedOn, @EvidenceJson, @Reason, @UserId);
            """, new { ctx.Current.TenantId, x.LegalEntityId, x.PartnerId, x.PolicyId, x.TransactionId, x.TransactionNo, x.ProjectId, x.PropertyId, x.LineType,
            x.StageKey, x.PeriodKey, x.LineKey, x.Amount, x.BaseAmount, x.Status, x.EarnedOn, x.EvidenceJson, x.Reason, ctx.Current.UserId });
        lines.Add(new LineRow(id, x.LegalEntityId, x.PartnerId, x.PolicyId, x.TransactionId, x.LineType, x.StageKey, x.LineKey, x.Amount, x.Status, x.EarnedOn,
            null));
        n.Count(x.LegalEntityId, created: 1);
    }

    // ------------------------------------------------------------------ pure helpers

    internal static CommissionPrice Price(AgencyDealFacts f) => new(f.ListPriceExVat ?? 0, f.DiscountTotal ?? 0, f.NetPriceExVat ?? 0,
        f.LandValueDeductible ?? 0, f.VatAmount ?? 0, f.MaintenanceFee ?? 0, f.TotalPrice ?? 0);

    private DateOnly? CountDate(LoadedPolicy p, AgencyDeal d) => p.Rules.Period?.CountOn switch
    {
        CommissionTriggers.DepositPaid => d.Facts.DepositPaidAt is { } x ? clock.ToBusinessDate(x) : null,
        CommissionTriggers.ContractSigned => d.Facts.ContractSignedAt is { } y ? clock.ToBusinessDate(y) : null,
        _ => null,
    };

    /// <summary>The business date the stage trigger happened for the deal, or null when not (yet).</summary>
    internal DateOnly? TriggerDate(CommissionStage s, AgencyDeal d)
    {
        var f = d.Facts;
        DateOnly? D(DateTime? t) => t is { } v ? clock.ToBusinessDate(v) : null;
        switch (s.Trigger)
        {
            case CommissionTriggers.DepositPaid: return D(f.DepositPaidAt);
            case CommissionTriggers.ContractSigned: return D(f.ContractSignedAt);
            case CommissionTriggers.HandoverCompleted: return D(f.HandedOverAt);
            default:
            {
                var value = Price(f).ContractValueIncVat;
                if (value <= 0) return null;
                var need = value * s.PaidPct!.Value / 100m;
                var sum = 0m;
                foreach (var m in d.Collections.OrderBy(c => c.At))
                {
                    sum += m.Amount;
                    if (sum >= need) return D(m.At);
                }
                return null;
            }
        }
    }

    internal static (LoadedPolicy? Policy, bool Ambiguous) Resolve(IEnumerable<LoadedPolicy> policies, AgencyDealFacts f, string? propertyType,
        DateOnly date, IReadOnlyDictionary<long, (long Id, long PartnerId, long ProjectId)> contracts)
    {
        var candidates = policies.Where(p => p.Row.Status == "ACTIVE" && p.Row.LegalEntityId == f.LegalEntityId && p.Row.EffectiveFrom <= date
                                             && (p.Row.EffectiveTo is null || p.Row.EffectiveTo >= date) && Matches(p.Scope, f, propertyType, contracts))
            .GroupBy(p => p.Row.PolicyCode).Select(g => g.MaxBy(p => p.Row.VersionNo)!).ToList();
        if (candidates.Count == 0) return (null, false);
        var top = candidates.Max(p => p.Row.Priority);
        var best = candidates.Where(p => p.Row.Priority == top).ToList();
        return best.Count == 1 ? (best[0], false) : (null, true);
    }

    internal static bool Matches(CommissionScope s, AgencyDealFacts f, string? propertyType,
        IReadOnlyDictionary<long, (long Id, long PartnerId, long ProjectId)> contracts)
    {
        if (s.ProjectIds.Length > 0 && !s.ProjectIds.Contains(f.ProjectId)) return false;
        if (s.PropertyTypes.Length > 0 && (propertyType is null || !s.PropertyTypes.Contains(propertyType.ToUpperInvariant()))) return false;
        if (s.PartnerIds.Length == 0 && s.DistributionContractIds.Length == 0) return true;
        return s.PartnerIds.Contains(f.AgencyPartnerId)
               || s.DistributionContractIds.Any(id => contracts.TryGetValue(id, out var c) && c.PartnerId == f.AgencyPartnerId && c.ProjectId == f.ProjectId);
    }

    private string Evidence(LoadedPolicy p, AgencyDeal d, CommissionDealResult r, CommissionStageAmount stage, decimal prior, DateOnly? trigger)
    {
        var f = d.Facts;
        return JsonSerializer.Serialize(new
        {
            policy = new { p.Row.Id, p.Row.PolicyCode, p.Row.VersionNo, p.Row.ClawbackMode },
            @base = new { code = r.BaseCode, amount = r.BaseAmount, components = Price(f) },
            r.PeriodKey, r.PeriodVolume, r.Provisional, items = r.Items, r.RawTotal, r.CappedPerTransaction, r.CappedPerPeriod, total = r.Total,
            rounding = new { p.Rules.RoundingMode, p.Rules.RoundingUnit },
            stage = new { stage.Key, stage.Trigger, stage.PaidPct, stage.Pct, stage.Amount, earnedOnChainBefore = prior, triggeredOn = trigger },
            inputs = new { f.Status, f.PropertyId, propertyType = d.PropertyType, f.ProjectId, f.PriceFixedAt, f.DepositPaidAt, f.ContractSignedAt, f.HandedOverAt,
                f.ClosedAt, f.SwappedFromTransactionId, collected = d.Collections.Sum(c => c.Amount) },
            amountsExcludeVat = true,
        }, Json);
    }

    internal sealed record LineRow(long Id, long LegalEntityId, long PartnerId, long? PolicyId, long? TransactionId, string LineType, string? StageKey,
        string LineKey, decimal Amount, string Status, DateOnly? EarnedOn, long? StatementId);

    private const string LineSelect = """
        SELECT l.Id, l.LegalEntityId, l.PartnerId, l.PolicyId, l.TransactionId, l.LineType, l.StageKey, l.LineKey, l.Amount, l.Status, l.EarnedOn, l.StatementId
        FROM agy.CommissionLine l
        """;
}
