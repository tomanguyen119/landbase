using System.Text;
using System.Text.Json;
using Dapper;
using LandBase.Modules.Agency.Commission;
using LandBase.Modules.Sales.Contracts;
using Microsoft.Data.SqlClient;
using LandBase.Platform.Abstractions;

namespace LandBase.IntegrationTests;

/// <summary>
/// Commission tax & accounting mechanism (ADR-080, BQ-24): without approved parameters every tax-dependent step is refused (RULE_NOT_CONFIGURED) and
/// nothing is computed; with them – VAT invoice recorded as issued with a mismatch warning, PIT withheld from the threshold / not withheld below it or
/// under a commitment, payment refused without invoice, cash flagged, NHAN_VIEN exported only. Accounting events exist only with an approved cost
/// method and become journal drafts only where accountants declared posting rules: deferral, recognition at handover / cancellation, clawback reversal.
/// </summary>
public sealed partial class SalesTests
{
    private static async Task<ApiUser.Result> PayeeAsync(ApiUser user, long partnerId, object profile)
    {
        var cur = await TenantScenario.Ok(user.Get($"/api/v1/agy/partners/{partnerId}/tax-profile"), Ok);
        var body = JsonSerializer.Deserialize<Dictionary<string, object?>>(JsonSerializer.Serialize(profile))!;
        body["rowVersion"] = Rv(cur);
        return await user.Put($"/api/v1/agy/partners/{partnerId}/tax-profile", body);
    }

    private async Task<long> ActivePartnerAsync(CommissionArrange c, string code, string tax)
    {
        var p = await TenantScenario.Ok(c.Adm.Post("/api/v1/agy/partners", new { partnerCode = code, partnerName = $"Người nhận {code}", taxCode = tax }), Created);
        await TenantScenario.Ok(c.Head.Post($"/api/v1/agy/partners/{p.Id}/activate", new { rowVersion = Rv(p) }), Ok);
        return p.Id;
    }

    private AgencyDeal TaxDeal(CommissionArrange c, long tx, long partner, string status, DateOnly deposit, decimal net, DateOnly? handedOver = null,
        DateOnly? closed = null) =>
        new(new AgencyDealFacts(tx, $"GD{tx}", c.A.T.LegalEntityId, c.A.Project, c.A.Tower, 900_000 + tx, partner, status, closed is null, null,
            At(deposit.AddDays(-3)), net, 0, net, 0, net / 10, 0, net * 1.1m, At(deposit), null, handedOver is { } h ? At(h) : null,
            closed is { } cl ? At(cl) : null), "APT", []);

    private static object OnePercentAtDeposit(long le, string code, object scope, string clawback) =>
        Policy(le, code, 10, scope, new { @base = "NET_PRICE_EX_VAT", components = new object[] { new { type = "PERCENT", pct = 1 } },
            rounding = new { mode = "DOWN", unit = 1 } }, new object[] { new { trigger = "DEPOSIT_PAID", pct = 100 } }, clawback);

    private static async Task<ApiUser.Result> StatementAsync(ApiUser adm, long partnerId, long le, DateOnly from, DateOnly to) =>
        await TenantScenario.Ok(adm.Post("/api/v1/agy/commission/statements", new { partnerId, legalEntityId = le, periodFrom = from.ToString("yyyy-MM-dd"),
            periodTo = to.ToString("yyyy-MM-dd") }), Created);

    private static JsonElement TaxOf(ApiUser.Result r) => r.Data.GetProperty("tax");

    [SkippableFact]
    public async Task Commission_tax_is_blocked_without_approved_parameters_then_invoice_pit_cash_and_hronline_export()
    {
        Skip.IfNot(db.Available, Skip_);
        var c = await ArrangeCommissionAsync(1);
        var (t, adm, head) = (c.A.T, c.Adm, c.Head);
        var le = t.LegalEntityId;
        var m0 = new DateOnly(BusinessToday.Year, BusinessToday.Month, 1).AddMonths(-1);
        var m0End = m0.AddMonths(1).AddDays(-1);
        var (dn, ind) = (c.PartnerA, c.PartnerB);
        var low = await ActivePartnerAsync(c, "CN-LOW", "0333333333");
        var committed = await ActivePartnerAsync(c, "CN-CK", "0344444444");
        var emp = await ActivePartnerAsync(c, "NV-01", "0355555555");

        // ------------------------------------------------------------------ nothing configured: status banner, no default anywhere
        var prm = (await TenantScenario.Ok(adm.Get($"/api/v1/agy/commission/tax-parameters?legalEntityId={le}"), Ok)).Data.EnumerateArray().ToList();
        Assert.Equal(5, prm.Count);
        Assert.All(prm, x => Assert.False(x.GetProperty("configured").GetBoolean()));

        // ------------------------------------------------------------------ payee tax profiles (personal identifiers only in PII documents)
        var clerkRole = await RoleAsync(t, "TAX_CLERK", "agy.partner.view", "agy.partner.manage", "doc.document.view", "doc.document.upload", "crm.customer.pii.view");
        var clerk = await UserWithRoleAsync(t, "taxclerk", clerkRole);
        await clerk.StepUp(TenantScenario.NewPassword);
        async Task<long> Doc(string title, string confidentiality) => (await TenantScenario.Ok(clerk.Upload("/api/v1/doc/documents", $"{title}.pdf",
            DocumentTests.Pdf(title), new Dictionary<string, string> { ["title"] = title, ["category"] = "OTHER", ["confidentiality"] = confidentiality }), Created)).Id;
        var idDoc = await Doc("CCCD", "PII");
        var commitDoc = await Doc("CamKet08", "PII");
        var internalDoc = await Doc("Thuong", "INTERNAL");
        Assert.Equal("FORBIDDEN", (await PayeeAsync(head, dn, new { payeeType = "DOANH_NGHIEP" })).ErrorCode);   // view only
        await TenantScenario.Ok(PayeeAsync(clerk, dn, new { payeeType = "DOANH_NGHIEP" }), Ok);
        Assert.Equal("VALIDATION_ERROR", (await PayeeAsync(clerk, ind, new { payeeType = "CA_NHAN", identityDocumentId = idDoc })).ErrorCode);   // no acknowledgement
        Assert.Equal("VALIDATION_ERROR", (await PayeeAsync(clerk, ind, new { payeeType = "CA_NHAN", identityDocumentId = internalDoc,
            acknowledgeLegalWarning = true })).ErrorCode);   // a personal document must be PII
        var indProfile = await TenantScenario.Ok(PayeeAsync(clerk, ind, new { payeeType = "CA_NHAN", identityDocumentId = idDoc, acknowledgeLegalWarning = true }), Ok);
        Assert.Contains("Luật Kinh doanh bất động sản 2023", indProfile.Data.GetProperty("legalWarning").GetString());
        await TenantScenario.Ok(PayeeAsync(clerk, low, new { payeeType = "CA_NHAN", identityDocumentId = idDoc, acknowledgeLegalWarning = true }), Ok);
        await TenantScenario.Ok(PayeeAsync(clerk, committed, new { payeeType = "CA_NHAN", identityDocumentId = idDoc, acknowledgeLegalWarning = true,
            pitCommitmentDocumentId = commitDoc, pitCommitmentYear = (short)BusinessToday.Year }), Ok);
        Assert.Equal("VALIDATION_ERROR", (await PayeeAsync(clerk, emp, new { payeeType = "NHAN_VIEN" })).ErrorCode);   // employee code required
        await TenantScenario.Ok(PayeeAsync(clerk, emp, new { payeeType = "NHAN_VIEN", employeeCode = "NV001" }), Ok);

        // ------------------------------------------------------------------ deals: 1% at deposit (10M on 1 bn; 5M on 500M)
        await ApprovePolicyAsync(adm, head, OnePercentAtDeposit(le, "HH-THUE", new { }, "NONE"));
        Api.AgencyDeals[c.A.TenantId] =
        [
            TaxDeal(c, 1, dn, "DEPOSITED", m0, 1_000_000_000m), TaxDeal(c, 2, ind, "DEPOSITED", m0, 1_000_000_000m),
            TaxDeal(c, 3, low, "DEPOSITED", m0, 500_000_000m), TaxDeal(c, 4, committed, "DEPOSITED", m0, 1_000_000_000m),
            TaxDeal(c, 5, emp, "DEPOSITED", m0, 1_000_000_000m),
        ];
        await TenantScenario.Ok(adm.Post("/api/v1/agy/commission/recalculate", new { }), Ok);
        var sDn = await StatementAsync(adm, dn, le, m0, m0End);
        var sInd = await StatementAsync(adm, ind, le, m0, m0End);
        var sLow = await StatementAsync(adm, low, le, m0, m0End);
        var sCk = await StatementAsync(adm, committed, le, m0, m0End);
        var sEmp = await StatementAsync(adm, emp, le, m0, m0End);
        Assert.Contains("COMMISSION_PIT_WITHHOLD_RATE", TaxOf(await TenantScenario.Ok(adm.Get($"/api/v1/agy/commission/statements/{sInd.Id}"), Ok))
            .GetProperty("missingParameters").EnumerateArray().Select(x => x.GetString()));

        // CA_NHAN without approved PIT parameters: refused, nothing computed, still a draft
        Assert.Equal("RULE_NOT_CONFIGURED", (await adm.Post($"/api/v1/agy/commission/statements/{sInd.Id}/submit", new { rowVersion = Rv(sInd) })).ErrorCode);
        var stillDraft = await TenantScenario.Ok(adm.Get($"/api/v1/agy/commission/statements/{sInd.Id}"), Ok);
        Assert.Equal("DRAFT", Status(stillDraft));
        Assert.Equal(JsonValueKind.Null, TaxOf(stillDraft).GetProperty("pitWithheld").ValueKind);
        // a commitment for this year needs no parameter: nothing withheld
        sCk = await TenantScenario.Ok(adm.Post($"/api/v1/agy/commission/statements/{sCk.Id}/submit", new { rowVersion = Rv(sCk) }), Ok);
        Assert.Equal((0m, "COMMITMENT"), (TaxOf(sCk).GetProperty("pitWithheld").GetDecimal(), TaxOf(sCk).GetProperty("pitExemptReason").GetString()));

        // DOANH_NGHIEP: approved, but no invoice ⇒ no payment; no VAT rate ⇒ no invoice
        sDn = await TenantScenario.Ok(adm.Post($"/api/v1/agy/commission/statements/{sDn.Id}/submit", new { rowVersion = Rv(sDn) }), Ok);
        await TenantScenario.Ok(ActAsync(head, "AGENCY_COMMISSION_STATEMENT", sDn.Id, "APPROVE"), Ok);
        sDn = await TenantScenario.Ok(adm.Get($"/api/v1/agy/commission/statements/{sDn.Id}"), Ok);
        Assert.Contains("AGY_COMMISSION_INVOICE_REQUIRED", TaxOf(sDn).GetProperty("paymentBlockers").EnumerateArray().Select(x => x.GetString()));
        Assert.Equal("WAITING_INVOICE", TaxOf(sDn).GetProperty("accountingStatus").GetString());
        Assert.Equal("AGY_COMMISSION_INVOICE_REQUIRED", (await c.Pay.Post($"/api/v1/agy/commission/statements/{sDn.Id}/mark-paid", new { rowVersion = Rv(sDn),
            paymentReference = "UNC-1", paidDate = Today, paymentMethod = "BANK_TRANSFER" })).ErrorCode);
        var invoice = new { invoiceNo = "00000045", invoiceSeries = "1C26TDL", invoiceDate = Today, lookupCode = "TRACUU-45", amountExVat = 10_000_000m,
            vatAmount = 800_000m };
        Assert.Equal("RULE_NOT_CONFIGURED", (await adm.Post($"/api/v1/agy/commission/statements/{sDn.Id}/invoice", Merge(invoice, Rv(sDn)))).ErrorCode);

        // ------------------------------------------------------------------ the chief accountant approves the parameters (values are test data)
        await ApproveRuleAsync(c.A.Maker, c.A.Approver, t, "COMMISSION_VAT_EXPECTED_RATE", new { ratePct = 10, toleranceVnd = 1000 });
        await ApproveRuleAsync(c.A.Maker, c.A.Approver, t, "COMMISSION_PIT_WITHHOLD_RATE", new { ratePct = 10 });
        await ApproveRuleAsync(c.A.Maker, c.A.Approver, t, "COMMISSION_PIT_WITHHOLD_THRESHOLD", new { amountVnd = 10_000_000, inclusive = true });
        await ApproveRuleAsync(c.A.Maker, c.A.Approver, t, "PAYMENT_NON_CASH_THRESHOLD", new { amountVnd = 5_000_000, inclusive = true });
        Assert.Equal("RULE_SCHEMA_INVALID", (await c.A.Maker.Post("/api/v1/core/rules/versions", new { ruleCode = "COMMISSION_COST_RECOGNITION",
            scopeLegalEntityId = le, value = new { method = "DEFER_TO_REVENUE" }, legalReference = "Test", effectiveFrom = Today })).ErrorCode);   // event required

        // invoice typed as issued: VAT 800k vs expected 1M ⇒ warning, not corrected
        sDn = await TenantScenario.Ok(adm.Post($"/api/v1/agy/commission/statements/{sDn.Id}/invoice", Merge(invoice, Rv(sDn))), Ok);
        Assert.Equal((800_000m, 1_000_000m), (TaxOf(sDn).GetProperty("invoiceVatAmount").GetDecimal(), TaxOf(sDn).GetProperty("expectedVatAmount").GetDecimal()));
        Assert.Equal(["INVOICE_VAT_MISMATCH"], TaxOf(sDn).GetProperty("invoiceWarnings").EnumerateArray().Select(x => x.GetString()));
        sDn = await TenantScenario.Ok(adm.Post($"/api/v1/agy/commission/statements/{sDn.Id}/invoice", Merge(invoice with { vatAmount = 1_000_000m }, Rv(sDn))), Ok);
        Assert.Empty(TaxOf(sDn).GetProperty("invoiceWarnings").EnumerateArray());
        // no cost-recognition method approved ⇒ no accounting event
        Assert.Equal("COST_RECOGNITION_NOT_CONFIGURED", TaxOf(sDn).GetProperty("accountingStatus").GetString());
        // paid in cash from the non-cash threshold: recorded, flagged
        sDn = await TenantScenario.Ok(c.Pay.Post($"/api/v1/agy/commission/statements/{sDn.Id}/mark-paid", new { rowVersion = Rv(sDn), paymentReference = "PC-01",
            paidDate = Today, paymentMethod = "CASH" }), Ok);
        Assert.Equal(("PAID", true, 11_000_000m), (Status(sDn), TaxOf(sDn).GetProperty("cashOverThreshold").GetBoolean(), TaxOf(sDn).GetProperty("netPaid").GetDecimal()));
        Assert.Empty(TaxOf(sDn).GetProperty("accountingEvents").EnumerateArray());

        // CA_NHAN at the threshold (10M, inclusive) ⇒ 10% withheld; below it (5M) ⇒ nothing withheld
        sInd = await TenantScenario.Ok(adm.Post($"/api/v1/agy/commission/statements/{sInd.Id}/submit", new { rowVersion = Rv(stillDraft) }), Ok);
        Assert.Equal((1_000_000m, 10m, 9_000_000m), (TaxOf(sInd).GetProperty("pitWithheld").GetDecimal(), TaxOf(sInd).GetProperty("pitRatePct").GetDecimal(),
            TaxOf(sInd).GetProperty("netPayable").GetDecimal()));
        sLow = await TenantScenario.Ok(adm.Post($"/api/v1/agy/commission/statements/{sLow.Id}/submit", new { rowVersion = Rv(sLow) }), Ok);
        Assert.Equal((0m, "BELOW_THRESHOLD"), (TaxOf(sLow).GetProperty("pitWithheld").GetDecimal(), TaxOf(sLow).GetProperty("pitExemptReason").GetString()));
        Assert.Equal("AGY_COMMISSION_INVOICE_NOT_APPLICABLE", (await adm.Post($"/api/v1/agy/commission/statements/{sInd.Id}/invoice",
            Merge(invoice, Rv(sInd)))).ErrorCode);
        foreach (var id in new[] { sInd.Id, sLow.Id, sCk.Id })
        {
            await TenantScenario.Ok(ActAsync(head, "AGENCY_COMMISSION_STATEMENT", id, "APPROVE"), Ok);
            var s = await TenantScenario.Ok(adm.Get($"/api/v1/agy/commission/statements/{id}"), Ok);
            var paid = await TenantScenario.Ok(c.Pay.Post($"/api/v1/agy/commission/statements/{id}/mark-paid", new { rowVersion = Rv(s), paymentReference = $"UNC-{id}",
                paidDate = Today, paymentMethod = "BANK_TRANSFER" }), Ok);
            Assert.False(TaxOf(paid).GetProperty("cashOverThreshold").GetBoolean());
        }

        // PIT register of the period (exportable)
        var range = $"legalEntityId={le}&from={Today}&to={Today}";
        var pit = (await TenantScenario.Ok(adm.Get($"/api/v1/agy/commission/reports/pit?{range}"), Ok)).Data.EnumerateArray().ToList();
        Assert.Equal(3, pit.Count);
        Assert.Equal(1_000_000m, pit.Sum(x => x.GetProperty("pitWithheld").GetDecimal()));
        Assert.Equal(9_000_000m, pit.Single(x => x.GetProperty("statementId").GetInt64() == sInd.Id).GetProperty("netPaid").GetDecimal());
        var csv = await adm.GetRaw($"/api/v1/agy/commission/reports/pit/export?{range}");
        Assert.Equal(System.Net.HttpStatusCode.OK, csv.Status);
        Assert.Contains("ThueTNCNKhauTru", Encoding.UTF8.GetString(csv.Bytes));

        // ADR-095 (BQ-177): PIT is final at the payment date (the figure at submission is kept as the estimate); the threshold is per payment – a
        // second payment below it to the same individual in the same month, together reaching it, is flagged (nothing withheld automatically)
        Assert.Equal(1_000_000m, TaxOf(await TenantScenario.Ok(adm.Get($"/api/v1/agy/commission/statements/{sInd.Id}"), Ok)).GetProperty("pitEstimated").GetDecimal());
        Assert.False(TaxOf(await TenantScenario.Ok(adm.Get($"/api/v1/agy/commission/statements/{sLow.Id}"), Ok)).GetProperty("pitSplitWarning").GetBoolean());
        var thisMonth = new DateOnly(BusinessToday.Year, BusinessToday.Month, 1);
        Api.AgencyDeals[c.A.TenantId] =
        [
            TaxDeal(c, 1, dn, "DEPOSITED", m0, 1_000_000_000m), TaxDeal(c, 2, ind, "DEPOSITED", m0, 1_000_000_000m),
            TaxDeal(c, 3, low, "DEPOSITED", m0, 500_000_000m), TaxDeal(c, 4, committed, "DEPOSITED", m0, 1_000_000_000m),
            TaxDeal(c, 5, emp, "DEPOSITED", m0, 1_000_000_000m), TaxDeal(c, 6, low, "DEPOSITED", BusinessToday, 500_000_000m),
        ];
        await TenantScenario.Ok(adm.Post("/api/v1/agy/commission/recalculate", new { }), Ok);
        var sLow2 = await StatementAsync(adm, low, le, thisMonth, thisMonth.AddMonths(1).AddDays(-1));
        sLow2 = await TenantScenario.Ok(adm.Post($"/api/v1/agy/commission/statements/{sLow2.Id}/submit", new { rowVersion = Rv(sLow2) }), Ok);
        Assert.Equal((5_000_000m, "BELOW_THRESHOLD"), (TaxOf(sLow2).GetProperty("pitBase").GetDecimal(), TaxOf(sLow2).GetProperty("pitExemptReason").GetString()));
        await TenantScenario.Ok(ActAsync(head, "AGENCY_COMMISSION_STATEMENT", sLow2.Id, "APPROVE"), Ok);
        sLow2 = await TenantScenario.Ok(adm.Get($"/api/v1/agy/commission/statements/{sLow2.Id}"), Ok);
        sLow2 = await TenantScenario.Ok(c.Pay.Post($"/api/v1/agy/commission/statements/{sLow2.Id}/mark-paid", new { rowVersion = Rv(sLow2),
            paymentReference = "UNC-LOW2", paidDate = Today, paymentMethod = "BANK_TRANSFER" }), Ok);
        Assert.Equal((0m, true), (TaxOf(sLow2).GetProperty("pitWithheld").GetDecimal(), TaxOf(sLow2).GetProperty("pitSplitWarning").GetBoolean()));

        // ------------------------------------------------------------------ NHAN_VIEN: approved, exported to HROnline, never paid here
        sEmp = await TenantScenario.Ok(adm.Post($"/api/v1/agy/commission/statements/{sEmp.Id}/submit", new { rowVersion = Rv(sEmp) }), Ok);
        await TenantScenario.Ok(ActAsync(head, "AGENCY_COMMISSION_STATEMENT", sEmp.Id, "APPROVE"), Ok);
        sEmp = await TenantScenario.Ok(adm.Get($"/api/v1/agy/commission/statements/{sEmp.Id}"), Ok);
        Assert.Equal("AGY_COMMISSION_EMPLOYEE_EXPORT_ONLY", (await c.Pay.Post($"/api/v1/agy/commission/statements/{sEmp.Id}/mark-paid", new { rowVersion = Rv(sEmp),
            paymentReference = "X", paidDate = Today, paymentMethod = "BANK_TRANSFER" })).ErrorCode);
        Assert.Equal(System.Net.HttpStatusCode.Forbidden, (await head.GetRaw($"/api/v1/agy/commission/statements/{sEmp.Id}/export-hronline")).Status);
        var hr = await adm.GetRaw($"/api/v1/agy/commission/statements/{sEmp.Id}/export-hronline");
        var hrText = Encoding.UTF8.GetString(hr.Bytes);
        Assert.Contains("NV001", hrText);
        Assert.Contains("10000000", hrText);
        Assert.Equal("AGY_COMMISSION_EXPORT_NOT_APPLICABLE", (await adm.Get($"/api/v1/agy/commission/statements/{sDn.Id}/export-hronline")).ErrorCode);
        Assert.Equal("INVALID_TRANSITION", (await adm.Post($"/api/v1/agy/commission/statements/{sDn.Id}/invoice", Merge(invoice, Rv(sDn)))).ErrorCode);   // paid = closed

        // ------------------------------------------------------------------ isolation: agency portal and another tenant see none of it
        await TenantScenario.Ok(t.Admin.Post("/api/v1/core/portal-users", new { userType = "AGENCY", partnerId = dn, userName = "daily.thue",
            email = "daily.thue@example.test", fullName = "Đại lý thuế", initialPassword = TenantScenario.Password, legalEntityIds = new[] { le } }), Created);
        var portal = await t.SignInAsync(Api, "daily.thue");
        Assert.Equal("USER_TYPE_FORBIDDEN", (await portal.Get($"/api/v1/agy/partners/{dn}/tax-profile")).ErrorCode);
        Assert.Equal("USER_TYPE_FORBIDDEN", (await portal.Get($"/api/v1/agy/commission/reports/pit?{range}")).ErrorCode);
        var other = await TenantScenario.CreateAsync(db, Api);
        var otherRole = await RoleAsync(other, "CM_VIEW_X", "agy.commission.view", "agy.partner.view");
        var stranger = await UserWithRoleAsync(other, "cmviewx", otherRole);
        Assert.Equal("NOT_FOUND", (await stranger.Get($"/api/v1/agy/commission/statements/{sInd.Id}")).ErrorCode);
        Assert.Equal("NOT_FOUND", (await stranger.Get($"/api/v1/agy/partners/{ind}/tax-profile")).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await stranger.Get($"/api/v1/agy/commission/reports/pit?{range}")).ErrorCode);
        Assert.Empty((await TenantScenario.Ok(stranger.Get($"/api/v1/agy/commission/reports/pit?legalEntityId={other.LegalEntityId}&from={Today}&to={Today}"), Ok))
            .Data.EnumerateArray());

        // the database keeps the payee type / PIT of a submitted statement
        await using var rt = new SqlConnection(db.RuntimeConnectionString);
        await rt.OpenAsync();
        await rt.ExecuteAsync($"EXEC {SqlCompat.SetSessionContextProcedure} N'TenantId', @tenantId; EXEC {SqlCompat.SetSessionContextProcedure} N'LegalEntityIds', @le;",
            new { tenantId = c.A.TenantId, le = le.ToString() });
        Assert.Equal(51128, (await Assert.ThrowsAsync<SqlException>(() => rt.ExecuteAsync(
            "UPDATE agy.CommissionStatement SET PayeeType = 'DOANH_NGHIEP' WHERE Id = @Id", new { sEmp.Id }))).Number);
        Assert.Equal(229, (await Assert.ThrowsAsync<SqlException>(() => rt.ExecuteAsync("DELETE FROM agy.CommissionAccountingEvent"))).Number);
        Api.AgencyDeals.TryRemove(c.A.TenantId, out _);
    }

    [SkippableFact]
    public async Task Commission_accounting_events_defer_then_recognise_at_handover_and_cancellation_and_reverse_clawback_only_with_posting_rules()
    {
        Skip.IfNot(db.Available, Skip_);
        var c = await ArrangeCommissionAsync(1);
        var (t, adm, head) = (c.A.T, c.Adm, c.Head);
        var le = t.LegalEntityId;
        var m0 = new DateOnly(BusinessToday.Year, BusinessToday.Month, 1).AddMonths(-1);
        var m0End = m0.AddMonths(1).AddDays(-1);
        var (a, b) = (c.PartnerA, c.PartnerB);
        await TenantScenario.Ok(PayeeAsync(adm, a, new { payeeType = "DOANH_NGHIEP" }), Ok);
        await TenantScenario.Ok(PayeeAsync(adm, b, new { payeeType = "DOANH_NGHIEP" }), Ok);
        await ApproveRuleAsync(c.A.Maker, c.A.Approver, t, "COMMISSION_VAT_EXPECTED_RATE", new { ratePct = 10, toleranceVnd = 0 });
        await ApproveRuleAsync(c.A.Maker, c.A.Approver, t, "COMMISSION_COST_RECOGNITION", new { method = "DEFER_TO_REVENUE", recognitionEvent = "HANDOVER_COMPLETED" });
        // A keeps everything on cancellation (NONE); B gives everything back (REVERSE_ALL)
        await ApprovePolicyAsync(adm, head, OnePercentAtDeposit(le, "HH-A", new { partnerIds = new[] { a } }, "NONE"));
        await ApprovePolicyAsync(adm, head, OnePercentAtDeposit(le, "HH-B", new { partnerIds = new[] { b } }, "REVERSE_ALL"));
        var script = new List<AgencyDeal>
        {
            TaxDeal(c, 1, a, "DEPOSITED", m0, 1_000_000_000m), TaxDeal(c, 2, a, "DEPOSITED", m0, 1_000_000_000m), TaxDeal(c, 3, b, "DEPOSITED", m0, 1_000_000_000m),
        };
        Api.AgencyDeals[c.A.TenantId] = script;
        await TenantScenario.Ok(adm.Post("/api/v1/agy/commission/recalculate", new { }), Ok);

        async Task<ApiUser.Result> ApproveInvoicePay(ApiUser.Result s, decimal amount, decimal vat)
        {
            s = await TenantScenario.Ok(adm.Post($"/api/v1/agy/commission/statements/{s.Id}/submit", new { rowVersion = Rv(s) }), Ok);
            await TenantScenario.Ok(ActAsync(head, "AGENCY_COMMISSION_STATEMENT", s.Id, "APPROVE"), Ok);
            s = await TenantScenario.Ok(adm.Get($"/api/v1/agy/commission/statements/{s.Id}"), Ok);
            s = await TenantScenario.Ok(adm.Post($"/api/v1/agy/commission/statements/{s.Id}/invoice", new { invoiceNo = $"{s.Id:00000000}", invoiceSeries = "1C26TAA",
                invoiceDate = Today, amountExVat = amount, vatAmount = vat, rowVersion = Rv(s) }), Ok);
            return await TenantScenario.Ok(c.Pay.Post($"/api/v1/agy/commission/statements/{s.Id}/mark-paid", new { rowVersion = Rv(s), paymentReference = $"UNC-{s.Id}",
                paidDate = Today, paymentMethod = "BANK_TRANSFER" }), Ok);
        }
        var sa = await ApproveInvoicePay(await StatementAsync(adm, a, le, m0, m0End), 20_000_000m, 2_000_000m);
        var sb1 = await ApproveInvoicePay(await StatementAsync(adm, b, le, m0, m0End), 10_000_000m, 1_000_000m);
        // deferral per unit + VAT + payment; no posting rule yet ⇒ shown as waiting for a rule
        var evA = TaxOf(sa).GetProperty("accountingEvents").EnumerateArray().ToList();
        Assert.Equal(["COMMISSION_PAYMENT:BANK_TRANSFER:22000000", "COMMISSION_STATEMENT:DEFER_TO_REVENUE:10000000", "COMMISSION_STATEMENT:DEFER_TO_REVENUE:10000000",
                "COMMISSION_STATEMENT:VAT:2000000"],
            evA.Select(e => $"{e.GetProperty("sourceType").GetString()}:{e.GetProperty("variant").GetString()}:{e.GetProperty("amount").GetDecimal():0}").Order());
        Assert.All(evA, e => Assert.Equal("NO_POSTING_RULE", e.GetProperty("postingStatus").GetString()));
        var deferred = (await TenantScenario.Ok(adm.Get($"/api/v1/agy/commission/reports/deferred?legalEntityId={le}"), Ok)).Data.EnumerateArray().ToList();
        Assert.Equal([10_000_000m, 10_000_000m, 10_000_000m], deferred.Select(x => x.GetProperty("balance").GetDecimal()));

        // the ledger: without posting rules nothing is drafted – the events are reported as missing a rule
        var accRole = await RoleAsync(t, "KE_TOAN_HH", "gl.account.view", "gl.account.manage", "gl.period.manage", "gl.journal.view", "gl.journal.create",
            "gl.postingrule.manage");
        var acc = await UserWithRoleAsync(t, "ketoanhh", accRole);
        await acc.StepUp(TenantScenario.NewPassword);
        async Task<long> Account(string code, string type, string side) => (await TenantScenario.Ok(acc.Post("/api/v1/gl/accounts", new { accountCode = code,
            accountName = $"TK {code}", accountType = type, normalBalance = side }), Created)).Id;
        var period = await TenantScenario.Ok(acc.Post("/api/v1/gl/periods", new { periodCode = BusinessToday.ToString("yyyy-MM") }), Created);
        var none = await TenantScenario.Ok(acc.Post("/api/v1/gl/auto-entries", new { periodId = period.Id }), Ok);
        Assert.Equal(0, none.Data.GetProperty("created").GetInt32());
        Assert.Contains(none.Data.GetProperty("missingRules").EnumerateArray(), m => m.GetProperty("sourceType").GetString() == "COMMISSION_STATEMENT"
            && m.GetProperty("variant").GetString() == "DEFER_TO_REVENUE" && m.GetProperty("documents").GetInt32() == 3);

        // handover of unit 1, cancellation of unit 2 (NONE: nothing to claw back) and of unit 3 (REVERSE_ALL: clawback on its way)
        lock (script)
        {
            script[0] = TaxDeal(c, 1, a, "HANDED_OVER", m0, 1_000_000_000m, handedOver: BusinessToday);
            script[1] = TaxDeal(c, 2, a, "CANCELLED", m0, 1_000_000_000m, closed: BusinessToday);
            script[2] = TaxDeal(c, 3, b, "CANCELLED", m0, 1_000_000_000m, closed: BusinessToday);
        }
        Assert.Equal("FORBIDDEN", (await head.Post("/api/v1/agy/commission/accounting/sync", new { legalEntityId = le })).ErrorCode);
        var sync = await TenantScenario.Ok(adm.Post("/api/v1/agy/commission/accounting/sync", new { legalEntityId = le }), Ok);
        Assert.Equal(2, sync.Data.GetProperty("recognised").GetInt32());
        var rec = (await TenantScenario.Ok(adm.Get($"/api/v1/agy/commission/reports/recognised?legalEntityId={le}&from={Today}&to={Today}"), Ok)).Data
            .EnumerateArray().ToList();
        Assert.Equal(["GD1:HANDOVER:10000000", "GD2:CANCELLED:10000000"],
            rec.Select(x => $"{x.GetProperty("transactionNo").GetString()}:{x.GetProperty("variant").GetString()}:{x.GetProperty("amount").GetDecimal():0}").Order());
        // idempotent
        Assert.Equal((0, 0), ((await TenantScenario.Ok(adm.Post("/api/v1/agy/commission/accounting/sync", new { legalEntityId = le }), Ok)).Data
            .GetProperty("created").GetInt32(), (await TenantScenario.Ok(adm.Post("/api/v1/agy/commission/accounting/sync", new { legalEntityId = le }), Ok)).Data
            .GetProperty("recognised").GetInt32()));

        // clawback of unit 3 in the next statement: the agency's adjustment invoice reduces VAT; the agency pays back (REFUND)
        var thisMonth = new DateOnly(BusinessToday.Year, BusinessToday.Month, 1);
        var sb2 = await ApproveInvoicePay(await StatementAsync(adm, b, le, thisMonth, thisMonth.AddMonths(1).AddDays(-1)), -10_000_000m, -1_000_000m);
        Assert.Equal(-10_000_000m, sb2.Data.GetProperty("totalAmount").GetDecimal());
        Assert.Equal(["COMMISSION_PAYMENT:REFUND:11000000", "COMMISSION_REVERSAL:DEFER_TO_REVENUE:10000000", "COMMISSION_REVERSAL:VAT_REDUCTION:1000000"],
            TaxOf(sb2).GetProperty("accountingEvents").EnumerateArray()
                .Select(e => $"{e.GetProperty("sourceType").GetString()}:{e.GetProperty("variant").GetString()}:{e.GetProperty("amount").GetDecimal():0}").Order());
        await TenantScenario.Ok(adm.Post("/api/v1/agy/commission/accounting/sync", new { legalEntityId = le }), Ok);
        deferred = (await TenantScenario.Ok(adm.Get($"/api/v1/agy/commission/reports/deferred?legalEntityId={le}"), Ok)).Data.EnumerateArray().ToList();
        Assert.All(deferred, x => Assert.Equal(0m, x.GetProperty("balance").GetDecimal()));   // unit 3 reversed, not recognised as expense

        // accountants declare the rules (account numbers are their choice – test data) ⇒ balanced two-line drafts, nothing posted
        var (p242, p331, p1331, p112, p641) = (await Account("242", "ASSET", "DEBIT"), await Account("331", "LIABILITY", "CREDIT"),
            await Account("1331", "ASSET", "DEBIT"), await Account("112", "ASSET", "DEBIT"), await Account("641", "EXPENSE", "DEBIT"));
        foreach (var (type, variant, dr, cr) in new (string, string?, long, long)[]
                 {
                     ("COMMISSION_STATEMENT", "DEFER_TO_REVENUE", p242, p331), ("COMMISSION_STATEMENT", "VAT", p1331, p331),
                     ("COMMISSION_PAYMENT", "BANK_TRANSFER", p331, p112), ("COMMISSION_RECOGNITION", null, p641, p242),
                     ("COMMISSION_REVERSAL", "DEFER_TO_REVENUE", p331, p242),
                 })
            await TenantScenario.Ok(acc.Post("/api/v1/gl/posting-rules", new { sourceType = type, variant, debitAccountId = dr, creditAccountId = cr }), Created);
        var run = await TenantScenario.Ok(acc.Post("/api/v1/gl/auto-entries", new { periodId = period.Id }), Ok);
        // A: 2 units + VAT + payment; B1: unit + VAT + payment; 2 recognitions; B2: reversal (VAT reduction and refund have no rule)
        Assert.Equal(10, run.Data.GetProperty("created").GetInt32());
        Assert.Equal(["COMMISSION_PAYMENT:REFUND", "COMMISSION_REVERSAL:VAT_REDUCTION"], run.Data.GetProperty("missingRules").EnumerateArray()
            .Select(m => $"{m.GetProperty("sourceType").GetString()}:{m.GetProperty("variant").GetString()}").Order());
        foreach (var id in run.Data.GetProperty("entryIds").EnumerateArray().Select(x => x.GetInt64()))
        {
            var e = await TenantScenario.Ok(acc.Get($"/api/v1/gl/entries/{id}"), Ok);
            Assert.Equal("DRAFT", e.Data.GetProperty("status").GetString());
            Assert.Equal(e.Data.GetProperty("totalDebit").GetDecimal(), e.Data.GetProperty("totalCredit").GetDecimal());
        }
        Assert.Equal(0, (await TenantScenario.Ok(acc.Post("/api/v1/gl/auto-entries", new { periodId = period.Id }), Ok)).Data.GetProperty("created").GetInt32());
        sa = await TenantScenario.Ok(adm.Get($"/api/v1/agy/commission/statements/{sa.Id}"), Ok);
        Assert.All(TaxOf(sa).GetProperty("accountingEvents").EnumerateArray(), e => Assert.Equal("DRAFTED", e.GetProperty("postingStatus").GetString()));
        var recEvents = (await TenantScenario.Ok(adm.Get($"/api/v1/agy/commission/accounting/events?legalEntityId={le}&sourceType=COMMISSION_RECOGNITION"), Ok))
            .Data.EnumerateArray().ToList();
        Assert.Equal(2, recEvents.Count);
        Assert.All(recEvents, e => Assert.Equal("DRAFTED", e.GetProperty("postingStatus").GetString()));
        Api.AgencyDeals.TryRemove(c.A.TenantId, out _);
    }
}
