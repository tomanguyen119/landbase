using System.Text;
using System.Text.Json;
using LandBase.Modules.Agency.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.SharedKernel;

namespace LandBase.Modules.Agency.Commission;

/// <summary>
/// Tax block of commission statements (ADR-080, BQ-24). The payee type of the partner is frozen at submission; for CA_NHAN the PIT to withhold is
/// computed then from the approved rate and per-payment threshold (or not withheld under a valid commitment for the year); for DOANH_NGHIEP the
/// agency's invoice is recorded exactly as issued and compared with the expected VAT (warning, never corrected) and is required before the payment
/// is recorded; NHAN_VIEN statements are exported to HROnline and never paid here. A cash payment from the non-cash threshold is flagged.
/// Every rate / threshold comes from an approved rule version (RULE_NOT_CONFIGURED otherwise) and is recorded as evidence.
/// </summary>
public sealed partial class CommissionStatementService
{
    public static readonly string[] PaymentMethods = ["BANK_TRANSFER", "CASH"];

    internal sealed record PitResult(string PayeeType, decimal? Base, decimal? RatePct, decimal? Threshold, decimal? Withheld, string? ExemptReason,
        string? Evidence, IReadOnlyList<ResolvedRule> Rules);

    internal sealed record TaxRow(long Id, string? PayeeType, string? PartnerPayeeType, string? EmployeeCode, string? InvoiceNo, string? InvoiceSeries,
        DateOnly? InvoiceDate, string? InvoiceLookupCode, decimal? InvoiceAmountExVat, decimal? InvoiceVatAmount, decimal? ExpectedVatAmount,
        string? InvoiceWarningsJson, decimal? PitBase, decimal? PitRatePct, decimal? PitThreshold, decimal? PitWithheld, string? PitExemptReason,
        string? PaymentMethod, decimal? NetPaid, bool CashOverThreshold, DateTime? ExportedAt, decimal? PitEstimated = null, bool PitSplitWarning = false);

    /// <param name="on">The date the PIT is computed for: today at submission (an estimate, ADR-095), the actual payment date when the payment is
    /// recorded (the final figure – PIT is due when the income is paid).</param>
    private async Task<PitResult> PitAsync(StatementRow s, CancellationToken ct, DateOnly? on = null)
    {
        var p = await FirstAsync<(string? PayeeType, long? CommitmentDoc, short? CommitmentYear)>(
            "SELECT PayeeType, PitCommitmentDocumentId, PitCommitmentYear FROM agy.AgencyPartner WHERE Id = @PartnerId;", new { s.PartnerId });
        if (p.PayeeType is null)
            throw new BusinessRuleException("AGY_PAYEE_PROFILE_REQUIRED",
                "Khai báo hồ sơ thuế người nhận (doanh nghiệp / cá nhân / nhân viên) trên đối tác trước khi trình bảng kê.");
        if (p.PayeeType != "CA_NHAN") return new PitResult(p.PayeeType, null, null, null, null, null, null, []);
        var date = on ?? clock.BusinessToday;
        if (p.CommitmentDoc is not null && p.CommitmentYear == date.Year)
            return new PitResult("CA_NHAN", s.TotalAmount, null, null, 0, "COMMITMENT",
                JsonSerializer.Serialize(new { commitmentDocumentId = p.CommitmentDoc, commitmentYear = p.CommitmentYear, date }), []);
        var scope = new RuleScope(s.LegalEntityId);
        var rateRule = await rules.RequireAsync(CommissionTaxRules.PitWithholdRate, scope, date, ct);
        var thresholdRule = await rules.RequireAsync(CommissionTaxRules.PitWithholdThreshold, scope, date, ct);
        var rate = CommissionTax.Rate(rateRule).RatePct;
        var threshold = CommissionTax.Threshold(thresholdRule);
        var withheld = s.TotalAmount > 0 && threshold.Reached(s.TotalAmount) ? CommissionTax.Vnd(s.TotalAmount * rate / 100m) : 0m;
        var evidence = JsonSerializer.Serialize(new
        {
            date, rate = new { rateRule.VersionId, rateRule.VersionNo, ratePct = rate },
            threshold = new { thresholdRule.VersionId, thresholdRule.VersionNo, threshold.AmountVnd, threshold.Inclusive },
        });
        return new PitResult("CA_NHAN", s.TotalAmount, rate, threshold.AmountVnd, withheld, withheld == 0 ? "BELOW_THRESHOLD" : null, evidence,
            [rateRule, thresholdRule]);
    }

    internal async Task<TaxRow> TaxRowAsync(long id) => await FirstAsync<TaxRow>("""
        SELECT s.Id, s.PayeeType, p.PayeeType AS PartnerPayeeType, p.EmployeeCode, s.InvoiceNo, s.InvoiceSeries, s.InvoiceDate, s.InvoiceLookupCode,
               s.InvoiceAmountExVat, s.InvoiceVatAmount, s.ExpectedVatAmount, s.InvoiceWarningsJson, s.PitBase, s.PitRatePct, s.PitThreshold, s.PitWithheld,
               s.PitExemptReason, s.PaymentMethod, s.NetPaid, s.CashOverThreshold, s.ExportedAt, s.PitEstimated, s.PitSplitWarning
        FROM agy.CommissionStatement s JOIN agy.AgencyPartner p ON p.Id = s.PartnerId WHERE s.Id = @id;
        """, new { id }) ?? throw new NotFoundException("Bảng kê hoa hồng", id);

    /// <summary>
    /// ADR-095 (BQ-177): the threshold applies to each payment; several payments to the same individual in the same month, each below the threshold
    /// but together reaching it, are flagged for the chief accountant (possible splitting) – nothing is withheld automatically.
    /// </summary>
    private async Task<bool> PitSplitWarningAsync(StatementRow s, PitResult pit, DateOnly paidDate)
    {
        if (pit.PayeeType != "CA_NHAN" || pit.ExemptReason != "BELOW_THRESHOLD" || pit.Threshold is not { } threshold) return false;
        var monthStart = new DateOnly(paidDate.Year, paidDate.Month, 1);
        var others = await ScalarAsync<decimal>("""
            SELECT ISNULL(SUM(PitBase), 0) FROM agy.CommissionStatement
            WHERE PartnerId = @PartnerId AND LegalEntityId = @LegalEntityId AND Id <> @Id AND Status = 'PAID' AND IsDeleted = 0
              AND PitExemptReason = 'BELOW_THRESHOLD' AND PaidDate >= @monthStart AND PaidDate < @next;
            """, new { s.PartnerId, s.LegalEntityId, s.Id, monthStart, next = monthStart.AddMonths(1) });
        return others > 0 && others + (pit.Base ?? 0) >= threshold;
    }

    private static IEnumerable<string> Blockers(TaxRow t)
    {
        if (t.PayeeType is null) yield return "AGY_PAYEE_PROFILE_REQUIRED";
        else if (t.PayeeType == "NHAN_VIEN") yield return "AGY_COMMISSION_EMPLOYEE_EXPORT_ONLY";
        else if (t.PayeeType == "DOANH_NGHIEP" && t.InvoiceNo is null) yield return "AGY_COMMISSION_INVOICE_REQUIRED";
        else if (t.PayeeType == "CA_NHAN" && t.PitWithheld is null) yield return "AGY_COMMISSION_PIT_NOT_COMPUTED";
    }

    private static void EnsurePayable(TaxRow t)
    {
        switch (Blockers(t).FirstOrDefault())
        {
            case "AGY_PAYEE_PROFILE_REQUIRED":
                throw new BusinessRuleException("AGY_PAYEE_PROFILE_REQUIRED", "Bảng kê chưa có hồ sơ thuế người nhận.");
            case "AGY_COMMISSION_EMPLOYEE_EXPORT_ONLY":
                throw new BusinessRuleException("AGY_COMMISSION_EMPLOYEE_EXPORT_ONLY",
                    "Hoa hồng của nhân viên là thu nhập tiền lương: xuất sang HROnline để chi cùng kỳ lương, không ghi đã chi tại đây.");
            case "AGY_COMMISSION_INVOICE_REQUIRED":
                throw new BusinessRuleException("AGY_COMMISSION_INVOICE_REQUIRED", "Nhập hóa đơn GTGT của đại lý trước khi ghi đã chi.");
            case "AGY_COMMISSION_PIT_NOT_COMPUTED":
                throw new BusinessRuleException("AGY_COMMISSION_PIT_NOT_COMPUTED", "Chưa tính thuế TNCN khấu trừ – trả lại bảng kê và trình lại.");
        }
    }

    private async Task<StatementTaxDto> TaxAsync(StatementRow s, CancellationToken ct)
    {
        var t = await TaxRowAsync(s.Id);
        var today = clock.BusinessToday;
        var missing = new List<string>();
        foreach (var code in CommissionTax.Needed(t.PayeeType ?? t.PartnerPayeeType))
            if (await rules.ResolveAsync(code, new RuleScope(s.LegalEntityId), today, ct) is null) missing.Add(code);
        var events = s.Status is "APPROVED" or "PAID"
            ? await accountingQueries.EventsAsync(s.LegalEntityId, s.Id, null, null, null, null, ct)
            : [];
        string? accountingStatus = null;
        if (s.Status is not ("APPROVED" or "PAID")) accountingStatus = "NOT_APPROVED";
        else if (events.Count == 0)
            accountingStatus = t.PayeeType switch
            {
                "NHAN_VIEN" => "HRONLINE",
                null => "PAYEE_PROFILE_MISSING",
                "DOANH_NGHIEP" when t.InvoiceDate is null => "WAITING_INVOICE",
                _ => missing.Contains(CommissionTaxRules.CostRecognition) ? "COST_RECOGNITION_NOT_CONFIGURED" : "NO_EVENT",
            };
        var warnings = t.InvoiceWarningsJson is null ? [] : JsonSerializer.Deserialize<List<string>>(t.InvoiceWarningsJson) ?? [];
        return new StatementTaxDto(t.PayeeType, t.PartnerPayeeType, t.InvoiceNo, t.InvoiceSeries, t.InvoiceDate, t.InvoiceLookupCode, t.InvoiceAmountExVat,
            t.InvoiceVatAmount, t.ExpectedVatAmount, warnings, t.PitBase, t.PitRatePct, t.PitThreshold, t.PitWithheld, t.PitExemptReason,
            s.TotalAmount + (t.InvoiceVatAmount ?? 0) - (t.PitWithheld ?? 0), t.PaymentMethod, t.NetPaid, t.CashOverThreshold, t.ExportedAt, missing,
            Blockers(t).ToList(), accountingStatus, events, t.PitEstimated, t.PitSplitWarning);
    }

    /// <summary>Records (or replaces, until paid) the agency's VAT invoice of a submitted / approved DOANH_NGHIEP statement, as issued.</summary>
    public async Task<CommissionStatementDto> RecordInvoiceAsync(long id, StatementInvoiceRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(AgencyPermissions.CommissionStatementManage);
        var rv = Input.RowVersion(r.RowVersion);
        var no = Input.Text(r.InvoiceNo, "invoiceNo", 20);
        var series = Input.Text(r.InvoiceSeries, "invoiceSeries", 20);
        var date = Input.Required(r.InvoiceDate, "invoiceDate");
        if (date > clock.BusinessToday) throw ValidationException.For("invoiceDate", "Ngày hóa đơn không sau hôm nay.");
        var lookup = Input.Optional(r.LookupCode, "lookupCode", 100);
        var amount = WholeVnd(r.AmountExVat, "amountExVat");
        var vat = WholeVnd(r.VatAmount, "vatAmount");
        var s = await LoadAsync(id);
        if (s.Status is not ("SUBMITTED" or "APPROVED"))
            throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ nhập hóa đơn cho bảng kê đã trình hoặc đã duyệt, chưa chi.");
        var t = await TaxRowAsync(id);
        if (t.PayeeType != "DOANH_NGHIEP")
            throw new BusinessRuleException("AGY_COMMISSION_INVOICE_NOT_APPLICABLE", "Chỉ người nhận là doanh nghiệp xuất hóa đơn GTGT cho bảng kê.");
        var vatRule = await rules.RequireAsync(CommissionTaxRules.VatExpectedRate, new RuleScope(s.LegalEntityId), date, ct);
        var rate = CommissionTax.Rate(vatRule);
        var expected = CommissionTax.Vnd(s.TotalAmount * rate.RatePct / 100m);
        var warnings = new List<string>();
        if (amount != s.TotalAmount) warnings.Add("INVOICE_AMOUNT_MISMATCH");
        if (Math.Abs(vat - expected) > rate.ToleranceVnd) warnings.Add("INVOICE_VAT_MISMATCH");
        var warningsJson = JsonSerializer.Serialize(warnings);
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE agy.CommissionStatement SET InvoiceNo = @no, InvoiceSeries = @series, InvoiceDate = @date, InvoiceLookupCode = @lookup,
                        InvoiceAmountExVat = @amount, InvoiceVatAmount = @vat, ExpectedVatAmount = @expected, InvoiceWarningsJson = @warningsJson,
                        InvoiceRecordedBy = @UserId, InvoiceRecordedAt = SYSUTCDATETIME(), UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status IN ('SUBMITTED', 'APPROVED') AND RowVersion = @rv;
                    """, new { no, series, date, lookup, amount, vat, expected, warningsJson, me.UserId, id, rv }) == 0)
                throw new ConcurrencyConflictException();
            await rules.RecordEvaluationAsync(vatRule, Entity, id, JsonSerializer.Serialize(new { s.TotalAmount, amount, vat }),
                JsonSerializer.Serialize(new { expected, warnings }), ct);
            await audit.WriteAsync("RECORD_INVOICE", Entity, id, before: new { t.InvoiceNo, t.InvoiceSeries, t.InvoiceDate, t.InvoiceAmountExVat, t.InvoiceVatAmount },
                after: new { no, series, date, lookup, amount, vat, expected, warnings }, legalEntityId: s.LegalEntityId, ct: ct);
            if (s.Status == "APPROVED") await accounting.SyncStatementAsync(id, ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    /// <summary>
    /// CSV of an approved NHAN_VIEN statement for HROnline (commission is salary income, taxed and paid with the payroll there – BQ-164). The final
    /// HROnline format is still awaited: one row per unit with the employee code, statement, period and amount before tax.
    /// </summary>
    public async Task<(byte[] Content, string FileName)> ExportHrOnlineAsync(long id, CancellationToken ct = default)
    {
        permissions.Ensure(AgencyPermissions.CommissionStatementManage);
        var s = await LoadAsync(id);
        var t = await TaxRowAsync(id);
        if (t.PayeeType != "NHAN_VIEN") throw new BusinessRuleException("AGY_COMMISSION_EXPORT_NOT_APPLICABLE", "Chỉ xuất HROnline cho bảng kê của nhân viên.");
        if (s.Status != "APPROVED") throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ xuất bảng kê đã duyệt.");
        var detail = await DetailAsync(s);
        var sb = new StringBuilder();
        sb.AppendLine("MaNhanVien,SoBangKe,TuNgay,DenNgay,MaGiaoDich,SoTienHoaHong,SoDong");
        foreach (var u in detail.Units)
            Csv.Row(sb, t.EmployeeCode, s.StatementNo, s.PeriodFrom, s.PeriodTo, u.TransactionNo, u.Amount, u.Lines);
        await Db.InTransactionAsync(async () =>
        {
            await ExecAsync("UPDATE agy.CommissionStatement SET ExportedAt = SYSUTCDATETIME(), ExportedBy = @UserId WHERE Id = @id AND Status = 'APPROVED';",
                new { me.UserId, id });
            await audit.WriteAsync("EXPORT_HRONLINE", Entity, id, after: new { s.TotalAmount, units = detail.Units.Count }, legalEntityId: s.LegalEntityId, ct: ct);
        }, ct: ct);
        return (Csv.Bytes(sb), $"hronline-{s.StatementNo}.csv");
    }

    private static decimal WholeVnd(decimal? value, string field)
    {
        var v = Input.Required(value, field);
        if (v != decimal.Round(v) || Math.Abs(v) > 1_000_000_000_000m) throw ValidationException.For(field, "Số đồng nguyên.");
        return v;
    }
}
