using LandBase.Modules.Accounting.Contracts;
using LandBase.SharedKernel;
using Microsoft.Data.SqlClient;

namespace LandBase.Modules.Accounting;

/// <param name="ConfirmRevenueAccount">A06 audit (ADR-117): a RECEIPT rule crediting / a CUSTOMER_REFUND rule debiting an account the accountants declared
/// as REVENUE treats customer money (deposits, instalments before handover) as revenue. The system does not decide the accounting treatment
/// (BQ-27, BQ-136): it asks the accountant to confirm that choice explicitly; the confirmation is recorded in the audit log.</param>
public sealed record PostingRuleRequest(long? LegalEntityId, string? SourceType, string? Variant, long? DebitAccountId, long? CreditAccountId, string? Description,
    bool? ConfirmRevenueAccount = null);
public sealed record PostingRuleDto(long Id, long LegalEntityId, string SourceType, string? Variant, long DebitAccountId, string DebitAccountCode,
    long CreditAccountId, string CreditAccountCode, string? Description, string Status, long? CreatedBy, DateTime CreatedAt, string RowVersion);
public sealed record AutoEntryRequest(long? LegalEntityId, long? PeriodId);
public sealed record MissingRule(string SourceType, string? Variant, int Documents, decimal Amount);
public sealed record AutoEntryFailure(string SourceType, string SourceNo, string Message);
public sealed record AutoEntryResult(long LegalEntityId, string PeriodCode, int Created, int AlreadyJournalised, IReadOnlyList<long> EntryIds,
    IReadOnlyList<MissingRule> MissingRules, IReadOnlyList<AutoEntryFailure> Failures);

/// <summary>
/// Automatic journal drafts (ADR-041, decision of 18/12/2026: "hạch toán tự động nhưng cho điều chỉnh"). Accountants declare posting rules
/// (source type + optional variant → debit / credit account). Preparing drafts for a period reads the final documents of every source module
/// in the period and creates one DRAFT entry per document not yet journalised, on the rule's accounts, with the document's project. Drafts
/// are ordinary entries: they can be edited or cancelled, then are submitted and posted by a second person. Nothing is posted automatically;
/// a document without an active rule is reported, not guessed.
/// </summary>
public sealed partial class LedgerService
{
    public const string RuleEntity = "gl.PostingRule";

    public async Task<IReadOnlyList<PostingRuleDto>> RulesAsync(long? legalEntityId, CancellationToken ct = default)
    {
        permissions.Ensure(AccountingPermissions.JournalView);
        return (await QueryAsync<PostingRuleDto>(RuleSelect + "\n" + """
             WHERE r.IsDeleted = 0 AND (@le IS NULL OR r.LegalEntityId = @le)
             ORDER BY CASE r.Status WHEN 'ACTIVE' THEN 0 ELSE 1 END, r.SourceType, r.Variant;
            """, new { le = legalEntityId })).ToList();
    }

    public async Task<PostingRuleDto> CreateRuleAsync(PostingRuleRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(AccountingPermissions.PostingRuleManage);
        var le = LegalEntity(r.LegalEntityId);
        var type = Input.OneOf(r.SourceType, "sourceType", PostingSourceTypes.All);
        var variant = string.IsNullOrWhiteSpace(r.Variant) ? null : Input.Code(r.Variant, "variant");
        var (debit, credit) = (Input.Required(r.DebitAccountId, "debitAccountId"), Input.Required(r.CreditAccountId, "creditAccountId"));
        if (debit == credit) throw ValidationException.For("creditAccountId", "TK Nợ và TK Có phải khác nhau.");
        var types = new Dictionary<string, string>();
        foreach (var (id, field) in new[] { (debit, "debitAccountId"), (credit, "creditAccountId") })
        {
            var a = (await AccountsByIdAsync([id])).FirstOrDefault();
            if (a is null || a.LegalEntityId != le || !a.IsPosting || a.Status != "ACTIVE")
                throw ValidationException.For(field, "Tài khoản phải là tài khoản chi tiết đang dùng của pháp nhân.");
            types[field] = a.AccountType;
        }
        var customerMoneyAsRevenue = CustomerMoneyAsRevenue(type, types["debitAccountId"], types["creditAccountId"]);
        if (customerMoneyAsRevenue && r.ConfirmRevenueAccount != true)
            throw new BusinessRuleException("GL_RULE_CUSTOMER_MONEY_AS_REVENUE", type == PostingSourceTypes.Receipt
                ? "Quy tắc ghi Có tài khoản Doanh thu cho mọi phiếu thu: tiền cọc và tiền khách trả theo tiến độ trước bàn giao sẽ thành doanh thu. " +
                  "Kế toán trưởng xác nhận cách hạch toán này (confirmRevenueAccount) hoặc chọn tài khoản người mua trả tiền trước / doanh thu chưa thực hiện."
                : "Quy tắc ghi Nợ tài khoản Doanh thu cho mọi khoản hoàn tiền khách hàng: chỉ đúng nếu tiền thu đã ghi nhận là doanh thu. " +
                  "Kế toán trưởng xác nhận cách hạch toán này (confirmRevenueAccount).");
        var description = Input.Optional(r.Description, "description", 255);
        long newId;
        try
        {
            newId = await Db.InTransactionAsync(async () =>
            {
                var id = await ScalarAsync<long>("""
                    INSERT INTO gl.PostingRule (TenantId, LegalEntityId, SourceType, Variant, DebitAccountId, CreditAccountId, Description, Status, CreatedBy)
                    VALUES (@TenantId, @le, @type, @variant, @debit, @credit, @description, 'ACTIVE', @UserId);
                    SELECT CAST(SCOPE_IDENTITY() AS bigint);
                    """, new { me.TenantId, le, type, variant, debit, credit, description, me.UserId });
                await audit.WriteAsync("CREATE", RuleEntity, id, after: new { type, variant, debit, credit, customerMoneyAsRevenueConfirmed = customerMoneyAsRevenue },
                    legalEntityId: le, ct: ct);
                return id;
            }, ct: ct);
        }
        catch (SqlException ex) when (ex.Number is 2601 or 2627)
        {
            throw new BusinessRuleException("GL_RULE_EXISTS", "Đã có quy tắc đang dùng cho loại chứng từ / biến thể này – ngưng quy tắc cũ trước.");
        }
        return (await RulesAsync(le, ct)).Single(x => x.Id == newId);
    }

    /// <summary>A rule is never edited (drafts already prepared keep their accounts); it is deactivated and a new one declared.</summary>
    public async Task<PostingRuleDto> DeactivateRuleAsync(long id, JournalActionRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(AccountingPermissions.PostingRuleManage);
        var rv = RowVersion(r.RowVersion);
        var rule = (await RulesAsync(null, ct)).FirstOrDefault(x => x.Id == id && me.LegalEntityIds.Contains(x.LegalEntityId))
            ?? throw new NotFoundException("Quy tắc định khoản", id);
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE gl.PostingRule SET Status = 'INACTIVE', UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = 'ACTIVE' AND CAST(RowVersion AS bigint) = @rv;
                    """, new { id, rv, me.UserId }) == 0) throw new ConcurrencyConflictException();
            await audit.WriteAsync("DEACTIVATE", RuleEntity, id, before: new { rule.Status }, after: new { Status = "INACTIVE" }, legalEntityId: rule.LegalEntityId, ct: ct);
        }, ct: ct);
        return (await RulesAsync(rule.LegalEntityId, ct)).Single(x => x.Id == id);
    }

    /// <summary>Prepares DRAFT entries for the documents of an OPEN period that have none yet (idempotent: run it again any time).</summary>
    public async Task<AutoEntryResult> PrepareAutoEntriesAsync(AutoEntryRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(AccountingPermissions.JournalCreate);
        var le = LegalEntity(r.LegalEntityId);
        var periodId = Input.Required(r.PeriodId, "periodId");
        var period = await FirstAsync<(long Id, string PeriodCode, DateOnly StartDate, DateOnly EndDate, string Status)>(
            "SELECT Id, PeriodCode, StartDate, EndDate, Status FROM gl.FiscalPeriod WHERE Id = @periodId AND LegalEntityId = @le AND IsDeleted = 0;",
            new { periodId, le });
        if (period == default) throw new NotFoundException("Kỳ kế toán", periodId);
        if (period.Status != "OPEN") throw new BusinessRuleException("GL_PERIOD_CLOSED", "Kỳ kế toán đã khóa.");

        var rules = (await RulesAsync(le, ct)).Where(x => x.Status == "ACTIVE").ToList();
        var candidates = new List<PostingCandidate>();
        foreach (var source in sources) candidates.AddRange(await source.ListAsync(le, period.StartDate, period.EndDate, ct));
        var existing = (await QueryAsync<(string SourceType, long SourceId)>("""
            SELECT SourceType, SourceId FROM gl.JournalEntry
            WHERE LegalEntityId = @le AND SourceId IS NOT NULL AND Status <> 'CANCELLED' AND IsDeleted = 0;
            """, new { le })).ToHashSet();

        var (created, already) = (new List<long>(), 0);
        var missing = new List<PostingCandidate>();
        var failures = new List<AutoEntryFailure>();
        foreach (var c in candidates.Where(c => c.Amount > 0).OrderBy(c => c.Date).ThenBy(c => c.SourceNo, StringComparer.Ordinal))
        {
            if (existing.Contains((c.SourceType, c.SourceId))) { already++; continue; }
            var rule = rules.FirstOrDefault(x => x.SourceType == c.SourceType && x.Variant == c.Variant)
                       ?? rules.FirstOrDefault(x => x.SourceType == c.SourceType && x.Variant is null);
            if (rule is null) { missing.Add(c); continue; }
            try
            {
                var amount = Math.Round(c.Amount, 0, MidpointRounding.AwayFromZero);
                var lines = await ValidateLinesAsync(le,
                [
                    new JournalLineRequest(rule.DebitAccountId, amount, null, c.Description, c.ProjectId),
                    new JournalLineRequest(rule.CreditAccountId, null, amount, c.Description, c.ProjectId),
                ], ct);
                var id = await Db.InTransactionAsync(async () =>
                {
                    var no = $"BT{clock.BusinessToday:yyMM}-{await ScalarAsync<long>("SELECT NEXT VALUE FOR gl.EntryNo;"):D6}";
                    var newId = await ScalarAsync<long>("""
                        INSERT INTO gl.JournalEntry (TenantId, LegalEntityId, EntryNo, EntryDate, PeriodId, Description, SourceType, SourceId, SourceNo,
                                                     TotalDebit, TotalCredit, Status, CreatedBy)
                        VALUES (@TenantId, @le, @no, @Date, @periodId, @Description, @SourceType, @SourceId, @SourceNo, @amount, @amount, 'DRAFT', @UserId);
                        SELECT CAST(SCOPE_IDENTITY() AS bigint);
                        """, new { me.TenantId, le, no, c.Date, periodId, Description = $"[Tự động] {c.Description}", c.SourceType, c.SourceId, c.SourceNo, amount, me.UserId });
                    await InsertLinesAsync(newId, lines);
                    await audit.WriteAsync("AUTO_DRAFT", JournalEntity, newId, after: new { no, c.SourceType, c.SourceNo, amount, ruleId = rule.Id },
                        legalEntityId: le, ct: ct);
                    return newId;
                }, ct: ct);
                created.Add(id);
            }
            catch (SqlException ex) when (ex.Number is 2601 or 2627) { already++; } // prepared concurrently by someone else
            catch (AppException ex) { failures.Add(new AutoEntryFailure(c.SourceType, c.SourceNo, ex.Message)); }
        }
        return new AutoEntryResult(le, period.PeriodCode, created.Count, already, created,
            missing.GroupBy(m => (m.SourceType, m.Variant)).Select(g => new MissingRule(g.Key.SourceType, g.Key.Variant, g.Count(), g.Sum(x => x.Amount))).ToList(),
            failures);
    }

    /// <summary>A06 audit (ADR-117): customer money (RECEIPT) credited to a REVENUE account, or a CUSTOMER_REFUND debited to one.</summary>
    internal static bool CustomerMoneyAsRevenue(string sourceType, string debitType, string creditType) =>
        (sourceType == PostingSourceTypes.Receipt && creditType == "REVENUE") || (sourceType == PostingSourceTypes.CustomerRefund && debitType == "REVENUE");

    private const string RuleSelect = """
        SELECT r.Id, r.LegalEntityId, r.SourceType, r.Variant, r.DebitAccountId, d.AccountCode AS DebitAccountCode, r.CreditAccountId,
               c.AccountCode AS CreditAccountCode, r.Description, r.Status, r.CreatedBy, r.CreatedAt, CONVERT(varchar(20), CAST(r.RowVersion AS bigint)) AS RowVersion
        FROM gl.PostingRule r JOIN gl.Account d ON d.Id = r.DebitAccountId JOIN gl.Account c ON c.Id = r.CreditAccountId
        """;
}
