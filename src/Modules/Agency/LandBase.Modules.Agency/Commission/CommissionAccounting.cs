using System.Text;
using System.Text.Json;
using LandBase.Modules.Accounting.Contracts;
using LandBase.Modules.Agency.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Modules.Agency.Commission;

public sealed record CommissionAccountingEventDto(long Id, string SourceType, string Variant, string SourceNo, long? StatementId, long PartnerId,
    long? TransactionId, string? TransactionNo, long? ProjectId, DateOnly EventDate, decimal Amount, string CostMethod, string Description,
    string PostingStatus, string? EntryNo, string? EntryStatus);
public sealed record AccountingSyncRequest(long? LegalEntityId);
public sealed record AccountingPending(long StatementId, string StatementNo, string Reason);
public sealed record AccountingSyncResult(int Statements, int Created, int Recognised, IReadOnlyList<AccountingPending> Pending);

public sealed record PitRegisterRow(long StatementId, string StatementNo, string PartnerCode, string PartnerName, string TaxCode, DateOnly PeriodFrom,
    DateOnly PeriodTo, DateOnly PaidDate, decimal PitBase, decimal? PitRatePct, decimal? PitThreshold, decimal PitWithheld, string? PitExemptReason,
    decimal NetPaid, string PaymentReference);
public sealed record DeferredBalanceRow(long? TransactionId, string? TransactionNo, long? ProjectId, long? PropertyId, string Kind, decimal Deferred,
    decimal Reversed, decimal Recognised, decimal Balance, DateOnly LastEventDate);
public sealed record RecognisedRow(long Id, DateOnly EventDate, string Period, string Variant, long? TransactionId, string? TransactionNo, long? ProjectId,
    long? PropertyId, decimal Amount, string SourceNo);

/// <summary>
/// Accounting events of agency commission (ADR-080) – the source documents of the automatic journal drafts (ADR-041). The economic event and its
/// variant are decided here; the accounts are only those an accountant declared in gl.PostingRule (no rule ⇒ the ledger reports the event as
/// missing a rule and nothing is drafted). Events are written once per key and never change (DENY UPDATE / DELETE); a draft entry is still edited,
/// submitted and posted by people – nothing is posted automatically and AI takes no part.
/// <list type="bullet">
/// <item>COMMISSION_STATEMENT – a statement approved (for DOANH_NGHIEP: and its invoice recorded), dated max(approval, invoice date), one per unit
/// (variant DEFER_TO_REVENUE / EXPENSE_IMMEDIATELY per the approved COMMISSION_COST_RECOGNITION; lines not tied to a unit: DEFER_UNALLOCATED),
/// plus VAT (invoice VAT as typed) and PIT (withheld – once the payment is recorded, dated the payment date: ADR-095).</item>
/// <item>COMMISSION_REVERSAL – clawback and negative unit totals of a statement (same variants), VAT_REDUCTION for a negative invoice VAT.</item>
/// <item>COMMISSION_PAYMENT – the payment recorded by a person (variant = payment method; REFUND when the agency owes money back).</item>
/// <item>COMMISSION_RECOGNITION – deferred commission of a unit recognised when the unit is handed over (HANDOVER) or the deal is cancelled /
/// terminated with nothing left to claw back (CANCELLED). Unit swaps move the balance to the new unit (SWAP_TRANSFER, ADR-095).</item>
/// </list>
/// Without an approved cost-recognition method no event is created (status COST_RECOGNITION_NOT_CONFIGURED); NHAN_VIEN statements are exported to
/// HROnline and get no event here.
/// </summary>
public sealed class CommissionAccounting(IDbSession db, IDataContextAccessor ctx, IBusinessRules rules, IClock clock) : RepositoryBase(db)
{
    public const string Defer = CommissionTax.DeferToRevenue;
    public const string Expense = CommissionTax.ExpenseImmediately;
    public const string Unallocated = "DEFER_UNALLOCATED";

    /// <summary>Creates the missing events of one APPROVED / PAID statement. Returns the number created and, when nothing can be created yet, why.</summary>
    internal async Task<(int Created, string? Pending)> SyncStatementAsync(long statementId, CancellationToken ct = default)
    {
        var s = await FirstAsync<StatementFacts>("""
            SELECT s.Id, s.LegalEntityId, s.StatementNo, s.PartnerId, p.PartnerName, s.Status, s.PayeeType, s.ApprovedAt, s.InvoiceDate, s.InvoiceVatAmount,
                   s.PitWithheld, s.PaidDate, s.PaymentMethod, s.NetPaid
            FROM agy.CommissionStatement s JOIN agy.AgencyPartner p ON p.Id = s.PartnerId WHERE s.Id = @statementId AND s.IsDeleted = 0;
            """, new { statementId });
        if (s is null || s.Status is not ("APPROVED" or "PAID") || s.ApprovedAt is null) return (0, null);
        if (s.PayeeType == "NHAN_VIEN") return (0, "HRONLINE");
        if (s.PayeeType is null) return (0, "PAYEE_PROFILE_MISSING");
        if (s.PayeeType == "DOANH_NGHIEP" && s.InvoiceDate is null) return (0, "WAITING_INVOICE");
        var approved = clock.ToBusinessDate(s.ApprovedAt.Value);
        var date = s.InvoiceDate is { } inv && inv > approved ? inv : approved;
        var rule = await rules.ResolveAsync(CommissionTaxRules.CostRecognition, new RuleScope(s.LegalEntityId), date, ct);
        if (rule is null) return (0, "COST_RECOGNITION_NOT_CONFIGURED");
        var method = CommissionTax.CostMethod(rule);

        var settings = CommissionAccountingSettings.From(await rules.ResolveAsync(CommissionAccountingSettings.RuleCode, new RuleScope(s.LegalEntityId), date, ct));
        var lines = (await QueryAsync<(long? TransactionId, string? TransactionNo, long? ProjectId, long? PropertyId, string LineType, decimal Amount,
            string? PeriodKey)>("""
            SELECT TransactionId, TransactionNo, ProjectId, PropertyId, LineType, Amount, PeriodKey FROM agy.CommissionLine
            WHERE StatementId = @statementId AND Status IN ('IN_STATEMENT', 'PAID') AND IsDeleted = 0;
            """, new { statementId })).ToList();
        var events = new List<NewEvent>();
        var evidence = new { rule = new { rule.RuleCode, rule.VersionId, rule.VersionNo }, method, statementId };
        foreach (var g in lines.GroupBy(l => l.TransactionId))
        {
            var first = g.First();
            var nonClaw = g.Where(l => l.LineType != "CLAWBACK").Sum(l => l.Amount);
            var claw = g.Where(l => l.LineType == "CLAWBACK").Sum(l => l.Amount);
            var deferAmount = Math.Max(0, nonClaw);
            var reverse = -(claw + Math.Min(0, nonClaw));
            var variant = method == Expense ? Expense : g.Key is null ? Unallocated : Defer;
            var unit = first.TransactionNo ?? "CHUNG";
            // ADR-095 (BQ-177): a target bonus not tied to a unit is spread over the units sold in its period by net price before VAT (setting).
            if (g.Key is null && variant == Unallocated && deferAmount > 0 && settings.UnallocatedBonus == CommissionAccountingSettings.Allocate)
            {
                var allocated = 0m;
                foreach (var period in g.Where(l => l.LineType != "CLAWBACK" && l.PeriodKey is not null).GroupBy(l => l.PeriodKey!))
                {
                    var amount = Math.Min(period.Sum(l => l.Amount), deferAmount - allocated);
                    if (amount <= 0) continue;
                    var units = await PeriodUnitsAsync(s.PartnerId, s.LegalEntityId, period.Key);
                    if (units.Count == 0) continue;
                    var total = units.Sum(u => u.NetPrice);
                    var left = amount;
                    for (var i = 0; i < units.Count; i++)
                    {
                        var u = units[i];
                        var share = i == units.Count - 1 ? left : Math.Round(amount * u.NetPrice / total, 0, MidpointRounding.ToZero);
                        left -= share;
                        if (share <= 0) continue;
                        events.Add(new NewEvent($"S:{statementId}:0:{period.Key}:{u.TransactionId}", PostingSourceTypes.CommissionStatement, Defer, u.TransactionId,
                            u.TransactionNo, u.ProjectId, u.PropertyId, date, share, $"{s.StatementNo}/TCT/{u.TransactionNo}",
                            $"Thưởng chỉ tiêu kỳ {period.Key} {s.StatementNo} – {s.PartnerName} – phân bổ căn {u.TransactionNo}"));
                    }
                    allocated += amount;
                }
                deferAmount -= allocated;
            }
            if (deferAmount > 0)
                events.Add(new NewEvent($"S:{statementId}:{g.Key ?? 0}", PostingSourceTypes.CommissionStatement, variant, g.Key, first.TransactionNo, first.ProjectId,
                    first.PropertyId, date, deferAmount, $"{s.StatementNo}/{unit}", $"Hoa hồng {s.StatementNo} – {s.PartnerName} – {unit}"));
            if (reverse > 0)
                events.Add(new NewEvent($"R:{statementId}:{g.Key ?? 0}", PostingSourceTypes.CommissionReversal, variant, g.Key, first.TransactionNo, first.ProjectId,
                    first.PropertyId, date, reverse, $"{s.StatementNo}/TH/{unit}", $"Thu hồi hoa hồng {s.StatementNo} – {s.PartnerName} – {unit}"));
        }
        if (s.PayeeType == "DOANH_NGHIEP" && s.InvoiceVatAmount is { } vat && vat != 0)
            events.Add(vat > 0
                ? new NewEvent($"V:{statementId}", PostingSourceTypes.CommissionStatement, "VAT", null, null, null, null, date, vat, $"{s.StatementNo}/VAT",
                    $"Thuế GTGT hóa đơn hoa hồng {s.StatementNo} – {s.PartnerName}")
                : new NewEvent($"V:{statementId}", PostingSourceTypes.CommissionReversal, "VAT_REDUCTION", null, null, null, null, date, -vat,
                    $"{s.StatementNo}/VAT", $"Giảm thuế GTGT hóa đơn hoa hồng {s.StatementNo} – {s.PartnerName}"));
        // ADR-095 (BQ-177): PIT is final only when the payment is recorded (rate / threshold at the actual payment date) – the event follows it.
        if (s.PayeeType == "CA_NHAN" && s.PitWithheld is > 0 && s.Status == "PAID" && s.PaidDate is { } pitDate)
            events.Add(new NewEvent($"P:{statementId}", PostingSourceTypes.CommissionStatement, "PIT", null, null, null, null, pitDate, s.PitWithheld.Value,
                $"{s.StatementNo}/TNCN", $"Thuế TNCN khấu trừ hoa hồng {s.StatementNo} – {s.PartnerName}"));
        if (s.Status == "PAID" && s.PaidDate is { } paid && s.NetPaid is { } net && net != 0 && s.PaymentMethod is { } pm)
            events.Add(new NewEvent($"PAY:{statementId}", PostingSourceTypes.CommissionPayment, net > 0 ? pm : "REFUND", null, null, null, null, paid, Math.Abs(net),
                $"{s.StatementNo}/CHI", $"Chi hoa hồng {s.StatementNo} – {s.PartnerName}"));

        var created = 0;
        foreach (var e in events)
            created += await InsertAsync(s.LegalEntityId, s.PartnerId, statementId, method, e, JsonSerializer.Serialize(evidence));
        return (created, null);
    }

    internal sealed record PeriodUnit(long TransactionId, string? TransactionNo, long? ProjectId, long? PropertyId, decimal NetPrice);

    /// <summary>Units the partner sold in a bonus period (their stage lines counted in it), weighted by net price before VAT, as the recalculation
    /// recorded it in the line evidence (ADR-076).</summary>
    private async Task<List<PeriodUnit>> PeriodUnitsAsync(long partnerId, long legalEntityId, string periodKey) =>
        (await QueryAsync<PeriodUnit>($"""
            SELECT l.TransactionId, MAX(l.TransactionNo) AS TransactionNo, MAX(l.ProjectId) AS ProjectId, MAX(l.PropertyId) AS PropertyId,
                   MAX(TRY_CAST({SqlCompat.JsonValue("l.EvidenceJson", "$.base.components.netPriceExVat")} AS decimal(19, 4))) AS NetPrice
            FROM agy.CommissionLine l
            WHERE l.PartnerId = @partnerId AND l.LegalEntityId = @legalEntityId AND l.LineType = 'STAGE' AND l.TransactionId IS NOT NULL
              AND l.Status <> 'REVERSED' AND l.IsDeleted = 0 AND {SqlCompat.JsonValue("l.EvidenceJson", "$.periodKey")} = @periodKey
            GROUP BY l.TransactionId
            HAVING MAX(TRY_CAST({SqlCompat.JsonValue("l.EvidenceJson", "$.base.components.netPriceExVat")} AS decimal(19, 4))) > 0
            ORDER BY l.TransactionId;
            """, new { partnerId, legalEntityId, periodKey })).ToList();

    internal sealed record NewEvent(string Key, string SourceType, string Variant, long? TransactionId, string? TransactionNo, long? ProjectId, long? PropertyId,
        DateOnly Date, decimal Amount, string SourceNo, string Description);

    internal async Task<int> InsertAsync(long legalEntityId, long partnerId, long? statementId, string costMethod, NewEvent e, string evidenceJson) =>
        await ExecAsync("""
            IF NOT EXISTS (SELECT 1 FROM agy.CommissionAccountingEvent WITH (UPDLOCK, HOLDLOCK) WHERE TenantId = @TenantId AND EventKey = @Key)
                INSERT INTO agy.CommissionAccountingEvent (TenantId, LegalEntityId, EventKey, SourceType, Variant, StatementId, PartnerId, TransactionId,
                    TransactionNo, ProjectId, PropertyId, EventDate, Amount, CostMethod, SourceNo, Description, EvidenceJson, CreatedBy)
                VALUES (@TenantId, @legalEntityId, @Key, @SourceType, @Variant, @statementId, @partnerId, @TransactionId, @TransactionNo, @ProjectId, @PropertyId,
                    @Date, @Amount, @costMethod, @SourceNo, @Description, @evidenceJson, @UserId);
            """, new { ctx.Current.TenantId, legalEntityId, e.Key, e.SourceType, e.Variant, statementId, partnerId, e.TransactionId, e.TransactionNo, e.ProjectId,
            e.PropertyId, e.Date, e.Amount, costMethod, SourceNo = Cut(e.SourceNo, 50), Description = Cut(e.Description, 500), evidenceJson, ctx.Current.UserId }) > 0
            ? 1 : 0;

    internal static string Cut(string s, int max) => s.Length <= max ? s : s[..max];

    private sealed record StatementFacts(long Id, long LegalEntityId, string StatementNo, long PartnerId, string PartnerName, string Status, string? PayeeType,
        DateTime? ApprovedAt, DateOnly? InvoiceDate, decimal? InvoiceVatAmount, decimal? PitWithheld, DateOnly? PaidDate, string? PaymentMethod, decimal? NetPaid);
}

/// <summary>
/// Recognition of deferred commission per unit (ADR-080, ③ and ⑤ of doc 11). State-derived and idempotent like the recalculation: for each unit with a
/// deferred balance (DEFER_TO_REVENUE statement events − reversals − recognitions), when the deal is handed over (first HANDED_OVER, M09 via the
/// agency feed) or has ended as cancelled / terminated / expired with no clawback still on its way to an approved statement, one recognition event
/// takes the remaining balance. The key carries the last deferral / reversal event, so a statement approved later recognises only its new part.
/// Runs in the hourly Worker job (after the recalculation) and from the manual "update accounting events" action. It never posts.
/// ADR-095 (BQ-177): a unit swap moves the balance left on the old unit to the new unit (AGY_COMMISSION_ACCOUNTING_SETTINGS, default
/// TRANSFER_TO_NEW_UNIT, pending the chief accountant) with a COMMISSION_RECOGNITION / SWAP_TRANSFER event on the old unit pointing at the new one
/// (CounterTransactionId); the new unit's deferred balance includes it and is recognised at its own handover. The move is a sub-ledger (per unit)
/// reclassification inside account 242: it is not offered to the journal drafts (same account on both sides); a swap across projects is listed
/// for the accountant to adjust by hand.
/// </summary>
public sealed class CommissionRecognition(IDbSession db, IAgencyDealSource source, IDataContextAccessor ctx, IClock clock, IBusinessRules rules)
    : RepositoryBase(db)
{
    private static readonly string[] Ended = ["CANCELLED", "TERMINATED", "EXPIRED", "RELEASED"];
    public const string SwapTransfer = "SWAP_TRANSFER";

    private async Task<List<Ev>> EventsAsync() => (await QueryAsync<Ev>("""
        SELECT Id, LegalEntityId, SourceType, Variant, PartnerId, TransactionId, TransactionNo, ProjectId, PropertyId, EventDate, Amount, CounterTransactionId
        FROM agy.CommissionAccountingEvent WHERE TransactionId IS NOT NULL AND CostMethod = 'DEFER_TO_REVENUE' AND IsDeleted = 0;
        """)).ToList();

    /// <summary>Per unit: deferred (own statement events + balances moved in by a swap) − reversed − recognised (incl. moved out).</summary>
    private static List<(long Tx, List<Ev> Evs, decimal Remaining)> Balances(List<Ev> events, IReadOnlyDictionary<long, AgencyDeal> deals)
    {
        var incoming = events.Where(e => e.Variant == SwapTransfer && e.CounterTransactionId is not null).ToLookup(e => e.CounterTransactionId!.Value);
        var list = new List<(long Tx, List<Ev> Evs, decimal Remaining)>();
        foreach (var tx in events.Select(e => e.TransactionId!.Value).Concat(incoming.Select(g => g.Key)).Distinct())
        {
            var own = events.Where(e => e.TransactionId == tx).ToList();
            var deferred = own.Where(e => e.SourceType == PostingSourceTypes.CommissionStatement && e.Variant == CommissionAccounting.Defer).Sum(e => e.Amount)
                           + incoming[tx].Sum(e => e.Amount);
            var reversed = own.Where(e => e.SourceType == PostingSourceTypes.CommissionReversal && e.Variant == CommissionAccounting.Defer).Sum(e => e.Amount);
            var recognised = own.Where(e => e.SourceType == PostingSourceTypes.CommissionRecognition).Sum(e => e.Amount);
            var remaining = deferred - reversed - recognised;
            var basis = own.Concat(incoming[tx]).ToList();
            if (remaining > 0 && deals.ContainsKey(tx) && basis.Count > 0) list.Add((tx, basis, remaining));
        }
        return list;
    }

    public async Task<int> RunAsync(CancellationToken ct = default)
    {
        var events = await EventsAsync();
        if (events.Count == 0) return 0;
        var deals = (await source.DealsAsync(null, ct)).ToDictionary(d => d.Facts.TransactionId);
        var created = 0;

        // ---------------------------------------------------------------- unit swaps: move the balance to the new unit (setting)
        foreach (var (tx, evs, remaining) in Balances(events, deals))
        {
            var f = deals[tx].Facts;
            if (f.Status != "SWAPPED_OUT") continue;
            var next = deals.Values.Where(d => d.Facts.SwappedFromTransactionId == tx).Select(d => d.Facts).OrderBy(x => x.TransactionId).FirstOrDefault();
            if (next is null) continue;
            var own = evs.Where(e => e.TransactionId == tx).ToList();
            var e0 = own.Count > 0 ? own[0] : evs[0];
            var swappedOn = clock.ToBusinessDate(f.ClosedAt ?? next.PriceFixedAt ?? clock.UtcNow);
            var settings = CommissionAccountingSettings.From(await rules.ResolveAsync(CommissionAccountingSettings.RuleCode, new RuleScope(e0.LegalEntityId),
                swappedOn, ct));
            if (settings.SwapDeferredBalance != CommissionAccountingSettings.Transfer) continue;
            var basis = evs.Where(e => e.SourceType != PostingSourceTypes.CommissionRecognition || e.TransactionId != tx).ToList();
            var last = basis.Max(e => e.EventDate);
            var date = swappedOn > last ? swappedOn : last;
            var anchor = basis.Max(e => e.Id);
            var no = f.TransactionNo;
            created += await InsertAsync(e0 with { TransactionId = tx }, new CommissionAccounting.NewEvent($"SWP:{tx}:{anchor}", PostingSourceTypes.CommissionRecognition,
                SwapTransfer, tx, f.TransactionNo, f.ProjectId, f.PropertyId, date, remaining, $"DC/{no}",
                $"Đổi căn: chuyển hoa hồng chờ phân bổ của {no} sang {next.TransactionNo}"),
                JsonSerializer.Serialize(new { trigger = SwapTransfer, swappedOn, anchorEventId = anchor, to = new { next.TransactionId, next.TransactionNo,
                    next.ProjectId, next.PropertyId }, crossProject = next.ProjectId != f.ProjectId, settings.RuleVersionId }),
                (next.TransactionId, next.TransactionNo, next.PropertyId));
        }
        if (created > 0) events = await EventsAsync();

        var candidates = Balances(events, deals);
        if (candidates.Count == 0) return created;
        var txs = candidates.Select(c => c.Tx).ToArray();
        // A cancelled deal waits while the recalculation has pending lines or a clawback is not yet in an approved statement with its events.
        var waiting = (await QueryAsync<long>("""
            SELECT DISTINCT l.TransactionId FROM agy.CommissionLine l LEFT JOIN agy.CommissionStatement s ON s.Id = l.StatementId
            WHERE l.IsDeleted = 0 AND l.TransactionId IN @txs
              AND (l.Status = 'PENDING'
                   OR (l.LineType = 'CLAWBACK' AND l.Status <> 'REVERSED'
                       AND (s.Id IS NULL OR s.Status NOT IN ('APPROVED', 'PAID')
                            OR NOT EXISTS (SELECT 1 FROM agy.CommissionAccountingEvent e WHERE e.StatementId = s.Id))));
            """, new { txs })).ToHashSet();
        foreach (var (tx, evs, remaining) in candidates)
        {
            var f = deals[tx].Facts;
            string variant;
            DateOnly trigger;
            if (f.HandedOverAt is { } h) (variant, trigger) = ("HANDOVER", clock.ToBusinessDate(h));
            else if (!f.IsActive && Ended.Contains(f.Status) && f.ClosedAt is { } closed && !waiting.Contains(tx)) (variant, trigger) = ("CANCELLED", clock.ToBusinessDate(closed));
            else continue;   // still selling, swapped out (balance moved or kept per setting) or waiting for a clawback
            var basis = evs.Where(e => e.SourceType != PostingSourceTypes.CommissionRecognition || e.TransactionId != tx).ToList();
            if (basis.Count == 0) continue;
            var last = basis.Max(e => e.EventDate);
            var date = trigger > last ? trigger : last;
            var anchor = basis.Max(e => e.Id);
            var e0 = evs.FirstOrDefault(e => e.TransactionId == tx) ?? evs[0] with { TransactionId = tx, TransactionNo = f.TransactionNo, ProjectId = f.ProjectId,
                PropertyId = f.PropertyId };
            var no = e0.TransactionNo ?? tx.ToString();
            created += await InsertAsync(e0, new CommissionAccounting.NewEvent($"REC:{tx}:{anchor}", PostingSourceTypes.CommissionRecognition, variant, tx,
                e0.TransactionNo, e0.ProjectId, e0.PropertyId, date, remaining, $"PB/{no}",
                variant == "HANDOVER" ? $"Phân bổ hoa hồng căn {no} khi bàn giao" : $"Kết chuyển hoa hồng căn {no} – giao dịch đã hủy"),
                JsonSerializer.Serialize(new { trigger = variant, triggerDate = trigger, anchorEventId = anchor, f.Status }));
        }
        return created;
    }

    private async Task<int> InsertAsync(Ev from, CommissionAccounting.NewEvent e, string evidence,
        (long TransactionId, string TransactionNo, long PropertyId)? counter = null) => await ExecAsync("""
        IF NOT EXISTS (SELECT 1 FROM agy.CommissionAccountingEvent WITH (UPDLOCK, HOLDLOCK) WHERE TenantId = @TenantId AND EventKey = @Key)
            INSERT INTO agy.CommissionAccountingEvent (TenantId, LegalEntityId, EventKey, SourceType, Variant, StatementId, PartnerId, TransactionId,
                TransactionNo, ProjectId, PropertyId, EventDate, Amount, CostMethod, SourceNo, Description, EvidenceJson, CounterTransactionId,
                CounterTransactionNo, CounterPropertyId, CreatedBy)
            VALUES (@TenantId, @LegalEntityId, @Key, @SourceType, @Variant, NULL, @PartnerId, @TransactionId, @TransactionNo, @ProjectId, @PropertyId,
                @Date, @Amount, 'DEFER_TO_REVENUE', @SourceNo, @Description, @evidence, @CounterTransactionId, @CounterTransactionNo, @CounterPropertyId, @UserId);
        """, new { ctx.Current.TenantId, from.LegalEntityId, e.Key, e.SourceType, e.Variant, from.PartnerId, e.TransactionId, e.TransactionNo, e.ProjectId,
        e.PropertyId, e.Date, e.Amount, SourceNo = CommissionAccounting.Cut(e.SourceNo, 50), Description = CommissionAccounting.Cut(e.Description, 500), evidence,
        CounterTransactionId = counter?.TransactionId, CounterTransactionNo = counter?.TransactionNo, CounterPropertyId = counter?.PropertyId,
        ctx.Current.UserId }) > 0 ? 1 : 0;

    private sealed record Ev(long Id, long LegalEntityId, string SourceType, string Variant, long PartnerId, long? TransactionId, string? TransactionNo,
        long? ProjectId, long? PropertyId, DateOnly EventDate, decimal Amount, long? CounterTransactionId);
}

/// <summary>Commission events of one source type for the automatic journal drafts (ADR-041); variant as decided above, accounts from the posting rules (gl).</summary>
internal sealed class CommissionPostingSource(IDbSession db, string sourceType) : RepositoryBase(db), IPostingSource
{
    public string SourceType => sourceType;

    public async Task<IReadOnlyList<PostingCandidate>> ListAsync(long legalEntityId, DateOnly from, DateOnly to, CancellationToken ct = default) =>
        (await QueryAsync<(long Id, string SourceNo, string Variant, DateOnly EventDate, decimal Amount, long? ProjectId, string Description)>("""
            SELECT Id, SourceNo, Variant, EventDate, Amount, ProjectId, Description FROM agy.CommissionAccountingEvent
            WHERE LegalEntityId = @legalEntityId AND SourceType = @sourceType AND EventDate BETWEEN @from AND @to AND IsDeleted = 0
              AND Variant <> 'SWAP_TRANSFER';   -- ADR-095: sub-ledger move inside 242, no journal draft
            """, new { legalEntityId, sourceType, from, to }))
        .Select(e => new PostingCandidate(sourceType, e.Id, e.SourceNo, e.Variant, e.EventDate, e.Amount, e.ProjectId, e.Description))
        .ToList();
}

/// <summary>API side of the commission accounting events: manual update, posting status, reports (PIT register, deferred balance, recognised).</summary>
public sealed class CommissionAccountingService(IDbSession db, ICurrentUser me, IPermissionChecker permissions, CommissionAccounting accounting,
    CommissionRecognition recognition, CommissionEngine engine, IPostingSourceStatus ledger, IAuditLog audit) : RepositoryBase(db)
{
    /// <summary>Recalculates, then creates the missing events of every approved / paid statement of the legal entity and the unit recognitions.</summary>
    public async Task<AccountingSyncResult> SyncAsync(AccountingSyncRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(AgencyPermissions.CommissionStatementManage);
        var le = LegalEntity(r.LegalEntityId);
        await engine.RecalculateAsync(null, null, null, ct);
        var statements = (await QueryAsync<(long Id, string StatementNo)>("""
            SELECT Id, StatementNo FROM agy.CommissionStatement WHERE LegalEntityId = @le AND Status IN ('APPROVED', 'PAID') AND IsDeleted = 0 ORDER BY Id;
            """, new { le })).ToList();
        var (created, recognised) = (0, 0);
        var pending = new List<AccountingPending>();
        await Db.InTransactionAsync(async () =>
        {
            foreach (var s in statements)
            {
                var (n, why) = await accounting.SyncStatementAsync(s.Id, ct);
                created += n;
                if (why is not null and not "HRONLINE") pending.Add(new AccountingPending(s.Id, s.StatementNo, why));
            }
            recognised = await recognition.RunAsync(ct);
            await audit.WriteAsync("ACCOUNTING_SYNC", CommissionStatementService.Entity, 0, after: new { le, created, recognised, pending = pending.Count },
                legalEntityId: le, ct: ct);
        }, ct: ct);
        return new AccountingSyncResult(statements.Count, created, recognised, pending);
    }

    internal async Task<IReadOnlyList<CommissionAccountingEventDto>> EventsAsync(long legalEntityId, long? statementId, long? transactionId, string? sourceType,
        DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        var rows = (await QueryAsync<EventRow>("""
            SELECT Id, SourceType, Variant, SourceNo, StatementId, PartnerId, TransactionId, TransactionNo, ProjectId, PropertyId, EventDate, Amount, CostMethod, Description
            FROM agy.CommissionAccountingEvent
            WHERE LegalEntityId = @legalEntityId AND IsDeleted = 0 AND (@statementId IS NULL OR StatementId = @statementId)
              AND (@transactionId IS NULL OR TransactionId = @transactionId) AND (@sourceType IS NULL OR SourceType = @sourceType)
              AND (@from IS NULL OR EventDate >= @from) AND (@to IS NULL OR EventDate <= @to)
            ORDER BY EventDate, Id;
            """, new { legalEntityId, statementId, transactionId, sourceType, from, to })).ToList();
        var states = (await ledger.StatesAsync(legalEntityId, rows.Select(e => (e.SourceType, e.Variant, e.Id)).ToList(), ct))
            .ToDictionary(x => (x.SourceType, x.SourceId));
        return rows.Select(e =>
        {
            var st = states.GetValueOrDefault((e.SourceType, e.Id));
            var status = st?.EntryStatus is { } es ? es == "POSTED" ? "POSTED" : "DRAFTED" : st?.RuleConfigured == true ? "READY" : "NO_POSTING_RULE";
            return new CommissionAccountingEventDto(e.Id, e.SourceType, e.Variant, e.SourceNo, e.StatementId, e.PartnerId, e.TransactionId, e.TransactionNo,
                e.ProjectId, e.EventDate, e.Amount, e.CostMethod, e.Description, status, st?.EntryNo, st?.EntryStatus);
        }).ToList();
    }

    public async Task<IReadOnlyList<CommissionAccountingEventDto>> ListEventsAsync(long? legalEntityId, long? statementId, long? transactionId,
        string? sourceType, DateOnly? from, DateOnly? to, CancellationToken ct = default)
    {
        permissions.Ensure(AgencyPermissions.CommissionView);
        return await EventsAsync(LegalEntity(legalEntityId), statementId, transactionId,
            Input.OptionalOneOf(sourceType, "sourceType", PostingSourceTypes.All.Where(t => t.StartsWith("COMMISSION_", StringComparison.Ordinal)).ToArray()),
            from, to, ct);
    }

    // ------------------------------------------------------------------ reports

    /// <summary>PIT withheld on commission paid to individuals, per payment date (for the monthly / quarterly declaration and the withholding vouchers).</summary>
    public async Task<IReadOnlyList<PitRegisterRow>> PitRegisterAsync(long? legalEntityId, DateOnly? from, DateOnly? to, CancellationToken ct = default)
    {
        permissions.Ensure(AgencyPermissions.CommissionView);
        var le = LegalEntity(legalEntityId);
        var (f, t) = Range(from, to);
        return (await QueryAsync<PitRegisterRow>("""
            SELECT s.Id AS StatementId, s.StatementNo, p.PartnerCode, p.PartnerName, p.TaxCode, s.PeriodFrom, s.PeriodTo, s.PaidDate, ISNULL(s.PitBase, s.TotalAmount) AS PitBase,
                   s.PitRatePct, s.PitThreshold, ISNULL(s.PitWithheld, 0) AS PitWithheld, s.PitExemptReason, ISNULL(s.NetPaid, 0) AS NetPaid, s.PaymentReference
            FROM agy.CommissionStatement s JOIN agy.AgencyPartner p ON p.Id = s.PartnerId
            WHERE s.LegalEntityId = @le AND s.Status = 'PAID' AND s.PayeeType = 'CA_NHAN' AND s.PaidDate BETWEEN @f AND @t AND s.IsDeleted = 0
            ORDER BY s.PaidDate, s.StatementNo;
            """, new { le, f, t })).ToList();
    }

    /// <summary>Deferred commission (prepaid, DEFER_TO_REVENUE) still carried per unit, and the part not tied to a unit.</summary>
    public async Task<IReadOnlyList<DeferredBalanceRow>> DeferredAsync(long? legalEntityId, long? projectId, DateOnly? asOf, CancellationToken ct = default)
    {
        permissions.Ensure(AgencyPermissions.CommissionView);
        var le = LegalEntity(legalEntityId);
        // ADR-095: a unit swap shows as moved out of the old unit (in Recognised) and moved into the new unit (in Deferred).
        return (await QueryAsync<DeferredBalanceRow>("""
            WITH e AS (
                SELECT TransactionId, TransactionNo, ProjectId, PropertyId, SourceType, Amount, EventDate, CostMethod, Variant
                FROM agy.CommissionAccountingEvent WHERE LegalEntityId = @le AND IsDeleted = 0
                UNION ALL
                SELECT CounterTransactionId, CounterTransactionNo, ProjectId, CounterPropertyId, 'COMMISSION_STATEMENT', Amount, EventDate, CostMethod,
                       'DEFER_TO_REVENUE'
                FROM agy.CommissionAccountingEvent WHERE LegalEntityId = @le AND IsDeleted = 0 AND Variant = 'SWAP_TRANSFER')
            SELECT TransactionId, MAX(TransactionNo) AS TransactionNo, MAX(ProjectId) AS ProjectId, MAX(PropertyId) AS PropertyId,
                   CASE WHEN TransactionId IS NULL THEN 'UNALLOCATED' ELSE 'UNIT' END AS Kind,
                   SUM(CASE WHEN SourceType = 'COMMISSION_STATEMENT' THEN Amount ELSE 0 END) AS Deferred,
                   SUM(CASE WHEN SourceType = 'COMMISSION_REVERSAL' THEN Amount ELSE 0 END) AS Reversed,
                   SUM(CASE WHEN SourceType = 'COMMISSION_RECOGNITION' THEN Amount ELSE 0 END) AS Recognised,
                   SUM(CASE WHEN SourceType = 'COMMISSION_STATEMENT' THEN Amount ELSE -Amount END) AS Balance,
                   MAX(EventDate) AS LastEventDate
            FROM e
            WHERE Variant IN ('DEFER_TO_REVENUE', 'DEFER_UNALLOCATED', 'HANDOVER', 'CANCELLED', 'SWAP_TRANSFER')
              AND CostMethod = 'DEFER_TO_REVENUE' AND (@projectId IS NULL OR ProjectId = @projectId) AND (@asOf IS NULL OR EventDate <= @asOf)
            GROUP BY TransactionId
            ORDER BY CASE WHEN TransactionId IS NULL THEN 1 ELSE 0 END, MAX(TransactionNo);
            """, new { le, projectId, asOf })).ToList();
    }

    /// <summary>Deferred commission recognised in a period (on handover or cancellation).</summary>
    public async Task<IReadOnlyList<RecognisedRow>> RecognisedAsync(long? legalEntityId, DateOnly? from, DateOnly? to, CancellationToken ct = default)
    {
        permissions.Ensure(AgencyPermissions.CommissionView);
        var le = LegalEntity(legalEntityId);
        var (f, t) = Range(from, to);
        return (await QueryAsync<RecognisedRow>("""
            SELECT Id, EventDate, FORMAT(EventDate, 'yyyy-MM') AS Period, Variant, TransactionId, TransactionNo, ProjectId, PropertyId, Amount, SourceNo
            FROM agy.CommissionAccountingEvent
            WHERE LegalEntityId = @le AND SourceType = 'COMMISSION_RECOGNITION' AND Variant <> 'SWAP_TRANSFER' AND EventDate BETWEEN @f AND @t
              AND IsDeleted = 0
            ORDER BY EventDate, Id;
            """, new { le, f, t })).ToList();
    }

    /// <summary>CSV (UTF-8 with BOM, opens in Excel) of one report.</summary>
    public async Task<(byte[] Content, string FileName)> ExportAsync(string? report, long? legalEntityId, DateOnly? from, DateOnly? to, long? projectId,
        CancellationToken ct = default)
    {
        var kind = Input.OneOf(report, "report", ["PIT", "DEFERRED", "RECOGNISED"]);
        var sb = new StringBuilder();
        switch (kind)
        {
            case "PIT":
                sb.AppendLine("SoBangKe,MaDoiTac,TenDoiTac,MaSoThue,TuNgay,DenNgay,NgayChi,ThuNhapChiuThue,TyLePct,Nguong,ThueTNCNKhauTru,LyDoKhongKhauTru,SoThucChi,ChungTuChi");
                foreach (var x in await PitRegisterAsync(legalEntityId, from, to, ct))
                    Csv.Row(sb, x.StatementNo, x.PartnerCode, x.PartnerName, x.TaxCode, x.PeriodFrom, x.PeriodTo, x.PaidDate, x.PitBase, x.PitRatePct, x.PitThreshold,
                        x.PitWithheld, x.PitExemptReason, x.NetPaid, x.PaymentReference);
                break;
            case "DEFERRED":
                sb.AppendLine("MaGiaoDich,DuAn,Can,Loai,DaTreo,DaThuHoi,DaPhanBo,ConLai,NgayPhatSinhCuoi");
                foreach (var x in await DeferredAsync(legalEntityId, projectId, to, ct))
                    Csv.Row(sb, x.TransactionNo, x.ProjectId, x.PropertyId, x.Kind, x.Deferred, x.Reversed, x.Recognised, x.Balance, x.LastEventDate);
                break;
            default:
                sb.AppendLine("Ngay,Ky,LyDo,MaGiaoDich,DuAn,Can,SoTien,SoChungTu");
                foreach (var x in await RecognisedAsync(legalEntityId, from, to, ct))
                    Csv.Row(sb, x.EventDate, x.Period, x.Variant, x.TransactionNo, x.ProjectId, x.PropertyId, x.Amount, x.SourceNo);
                break;
        }
        return (Csv.Bytes(sb), $"hoa-hong-{kind.ToLowerInvariant()}.csv");
    }

    private long LegalEntity(long? legalEntityId)
    {
        var le = Input.Required(legalEntityId, "legalEntityId");
        if (!me.LegalEntityIds.Contains(le)) throw ValidationException.For("legalEntityId", "Pháp nhân không thuộc phạm vi làm việc.");
        return le;
    }

    private static (DateOnly From, DateOnly To) Range(DateOnly? from, DateOnly? to)
    {
        var f = Input.Required(from, "from");
        var t = Input.Required(to, "to");
        if (t < f) throw ValidationException.For("to", "Đến ngày không trước từ ngày.");
        return (f, t);
    }

    private sealed record EventRow(long Id, string SourceType, string Variant, string SourceNo, long? StatementId, long PartnerId, long? TransactionId,
        string? TransactionNo, long? ProjectId, long? PropertyId, DateOnly EventDate, decimal Amount, string CostMethod, string Description);
}

/// <summary>Minimal CSV writer (RFC 4180 quoting; formula-leading cells neutralised so a name cannot run as an Excel formula).</summary>
internal static class Csv
{
    public static void Row(StringBuilder sb, params object?[] cells)
    {
        sb.AppendLine(string.Join(',', cells.Select(Cell)));
    }

    private static string Cell(object? v)
    {
        var s = v switch
        {
            null => "",
            DateOnly d => d.ToString("yyyy-MM-dd"),
            decimal m => m.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture),
            IFormattable f => f.ToString(null, System.Globalization.CultureInfo.InvariantCulture),
            _ => v.ToString() ?? "",
        };
        if (s.Length > 0 && "=+-@".Contains(s[0]) && v is string) s = "'" + s;
        return s.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? $"\"{s.Replace("\"", "\"\"")}\"" : s;
    }

    public static byte[] Bytes(StringBuilder sb) => [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(sb.ToString())];
}
