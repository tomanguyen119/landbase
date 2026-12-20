using System.Net;
using System.Text;
using System.Text.Json;
using Dapper;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;

namespace LandBase.IntegrationTests;

/// <summary>
/// ADR-097 – payables, payments, cash and bank, refunds: an invoice recorded against an order is paid only once it matches the order and the
/// receipts (3-way, tolerance in FIN_PAYABLES), only to the supplier's approved bank account, after a second person approved the payment request
/// (workflow PAYMENT_REQUEST) and by someone other than its author; Idempotency-Key on money POSTs; bank statement lines are suggested and
/// confirmed by a person; journal drafts only through an active posting rule; refunds approved by another person and paid through a request.
/// </summary>
public sealed partial class SalesTests
{
    [SkippableFact]
    public async Task Payables_are_paid_after_three_way_match_four_eyes_and_only_to_the_approved_bank_account()
    {
        Skip.IfNot(db.Available, Skip_);
        var (t, tenantId, _, _, _, _, _, _, project, _, _, _, _, _) = await ArrangeAsync(1);
        var buyerRole = await RoleAsync(t, "AP_BUYER", "prj.project.view", "pur.supplier.view", "pur.supplier.manage", "pur.supplier.bank.request",
            "pur.request.view", "pur.request.create", "pur.order.create", "pur.receipt.manage", "pur.invoice.record");
        var headRole = await RoleAsync(t, "AP_HEAD", "prj.project.view", "pur.supplier.view", "pur.request.view", "pur.request.approve", "pur.order.issue",
            "pur.supplier.bank.approve", "pur.invoice.review");
        var accRole = await RoleAsync(t, "AP_ACCOUNTANT", "prj.project.view", "pur.supplier.view", "fin.payable.view", "fin.payment.view", "fin.payment.request",
            "fin.payment.execute", "fin.cash.view", "fin.cash.manage", "fin.statement.manage", "gl.account.view", "gl.account.manage", "gl.period.manage",
            "gl.journal.view", "gl.journal.create", "gl.postingrule.manage");
        var chiefRole = await RoleAsync(t, "AP_CHIEF", "prj.project.view", "fin.payable.view", "fin.payment.view", "fin.payment.approve", "fin.payment.execute",
            "fin.cash.view", "fin.settings.manage", "rpt.dashboard.view");
        var viewRole = await RoleAsync(t, "AP_VIEW", "fin.payment.view");
        await TenantScenario.Ok(t.Admin.Post("/api/v1/wf/definitions", new { workflowCode = "PURREQ_AP", workflowName = "Duyệt đề nghị mua", documentType = "PURCHASE_REQUEST",
            variant = "STANDARD", priority = 0,
            steps = new[] { new { stepNo = 1, stepName = "Trưởng mua hàng", approvalMode = "ANY", approverType = "ROLE", approverRoleId = headRole } } }), Created);
        await TenantScenario.Ok(t.Admin.Post("/api/v1/wf/definitions", new { workflowCode = "PAYREQ", workflowName = "Duyệt đề nghị thanh toán",
            documentType = "PAYMENT_REQUEST", variant = "STANDARD", priority = 0,
            steps = new[] { new { stepNo = 1, stepName = "Kế toán trưởng", approvalMode = "ANY", approverType = "ROLE", approverRoleId = chiefRole } } }), Created);
        var buyer = await UserWithRoleAsync(t, "apbuyer", buyerRole);
        var head = await UserWithRoleAsync(t, "aphead", headRole);
        var acc = await UserWithRoleAsync(t, "apacc", accRole);
        var chief = await UserWithRoleAsync(t, "apchief", chiefRole);
        var viewer = await UserWithRoleAsync(t, "apview", viewRole);
        foreach (var u in new[] { head, acc, chief }) await u.StepUp(TenantScenario.NewPassword);

        // ------------------------------------------------------------------ an issued order, half received
        var sup = await TenantScenario.Ok(buyer.Post("/api/v1/pur/suppliers", new { supplierCode = "NCC-AP", supplierName = "Công ty Xây lắp AP",
            taxCode = "0109992001" }), Created);
        var req = await TenantScenario.Ok(buyer.Post("/api/v1/pur/requests", new { projectId = project, title = "Thi công móng",
            lines = new[] { new { description = "Cọc", unit = "cái", quantity = 10m, unitPrice = 10_000_000m } } }), Created);
        req = await TenantScenario.Ok(buyer.Post($"/api/v1/pur/requests/{req.Id}/submit", new { rowVersion = Rv(req) }), Ok);
        await TenantScenario.Ok(ActAsync(head, "PURCHASE_REQUEST", req.Id, "APPROVE", "Đồng ý"), Ok);
        var po = await TenantScenario.Ok(buyer.Post("/api/v1/pur/orders", new { requestId = req.Id, supplierId = sup.Id, vatAmount = 10_000_000m, paymentTermDays = 30,
            lines = new[] { new { description = "Cọc", unit = "cái", quantity = 10m, unitPrice = 10_000_000m, costCode = "XD.MONG" } } }), Created);
        po = await TenantScenario.Ok(head.Post($"/api/v1/pur/orders/{po.Id}/issue", new { rowVersion = Rv(po) }), Ok);
        var poLine = po.Data.GetProperty("lines")[0].GetProperty("id").GetInt64();
        await TenantScenario.Ok(buyer.Post($"/api/v1/pur/orders/{po.Id}/receipts", new { lines = new[] { new { orderLineId = poLine, quantity = 5m } } }), Ok);

        // ------------------------------------------------------------------ the invoice recorded by staff, accepted by a second person
        var invBody = new { supplierId = sup.Id, orderId = po.Id, invoiceNo = "hd-0001", invoiceDate = Today, amountBeforeTax = 100_000_000m,
            vatAmount = 10_000_000m, totalAmount = 110_000_000m };
        Assert.Equal("FORBIDDEN", (await acc.Post("/api/v1/pur/supplier-invoices", invBody)).ErrorCode);
        var inv = await TenantScenario.Ok(buyer.Post("/api/v1/pur/supplier-invoices", invBody), Created);
        Assert.Equal(("SUBMITTED", "INTERNAL", "HD-0001"), (Status(inv), inv.Data.GetProperty("source").GetString(), inv.Data.GetProperty("invoiceNo").GetString()));
        Assert.Equal((Conflict, "PUR_INVOICE_DUPLICATE"), ((await buyer.Post("/api/v1/pur/supplier-invoices", invBody)).Status,
            (await buyer.Post("/api/v1/pur/supplier-invoices", invBody)).ErrorCode));
        inv = await TenantScenario.Ok(head.Post($"/api/v1/pur/supplier-invoices/{inv.Id}/accept", new { rowVersion = Rv(inv) }), Ok);
        Assert.Equal("ACCEPTED", Status(inv));
        var apInv = await TenantScenario.Ok(buyer.Get($"/api/v1/pur/supplier-invoices/{inv.Id}"), Ok);
        // 3-way: 100M invoiced (before VAT) vs 100M ordered but only 50M received ⇒ MISMATCH by 50M (no tolerance configured)
        Assert.Equal(("MISMATCH", 50_000_000m), (apInv.Data.GetProperty("matchStatus").GetString(), apInv.Data.GetProperty("matchExcess").GetDecimal()));
        Assert.Equal(BusinessToday.AddDays(30).ToString("yyyy-MM-dd"), apInv.Data.GetProperty("dueDate").GetString());   // receipt date + 30 payment days

        // ------------------------------------------------------------------ the payment request: approved bank account only, no mismatched invoice
        object Request(string? account = null, decimal amount = 110_000_000m) => new { payeeType = "SUPPLIER", supplierId = sup.Id, purpose = "Thanh toán HĐ 0001",
            method = "BANK_TRANSFER", payeeBankAccountNo = account, allocations = new[] { new { invoiceId = inv.Id, amount } } };
        Assert.Equal("FORBIDDEN", (await viewer.Post("/api/v1/fin/payment-requests", Request())).ErrorCode);
        Assert.Equal("FIN_PAYEE_NO_BANK", (await acc.Post("/api/v1/fin/payment-requests", Request())).ErrorCode);
        var change = await TenantScenario.Ok(buyer.Post($"/api/v1/pur/suppliers/{sup.Id}/bank-changes", new { bankName = "Vietcombank",
            bankAccountNo = "0011001239999", bankAccountName = "CONG TY XAY LAP AP", reason = "Công văn của nhà cung cấp" }), Created);
        await TenantScenario.Ok(head.Post($"/api/v1/pur/supplier-bank-changes/{change.Id}/approve"), Ok);
        Assert.Equal("FIN_PAYEE_BANK_MISMATCH", (await acc.Post("/api/v1/fin/payment-requests", Request("9999000011112222"))).ErrorCode);
        Assert.Equal("AP_INVOICE_MISMATCH", (await acc.Post("/api/v1/fin/payment-requests", Request("0011 0012 39999"))).ErrorCode);
        await TenantScenario.Ok(buyer.Post($"/api/v1/pur/orders/{po.Id}/receipts", new { lines = new[] { new { orderLineId = poLine, quantity = 5m } } }), Ok);
        Assert.Equal("MATCHED", (await TenantScenario.Ok(buyer.Get($"/api/v1/pur/supplier-invoices/{inv.Id}"), Ok)).Data.GetProperty("matchStatus").GetString());
        Assert.Equal("FIN_OVER_ALLOCATION", (await acc.Post("/api/v1/fin/payment-requests", Request(amount: 110_000_001m))).ErrorCode);
        var pr = await TenantScenario.Ok(acc.Post("/api/v1/fin/payment-requests", Request()), Created);
        Assert.Equal(("DRAFT", 110_000_000m, "0011001239999"), (Status(pr), pr.Data.GetProperty("amount").GetDecimal(),
            pr.Data.GetProperty("payeeBankAccountNo").GetString()));
        pr = await TenantScenario.Ok(acc.Post($"/api/v1/fin/payment-requests/{pr.Id}/submit", new { rowVersion = Rv(pr) }), Ok);
        Assert.Equal("PENDING_APPROVAL", Status(pr));
        // the author has no approval task (excluded); the chief approves
        Assert.DoesNotContain((await TenantScenario.Ok(acc.Get("/api/v1/wf/tasks?box=inbox"), Ok)).Data.GetProperty("items").EnumerateArray(),
            x => x.GetProperty("documentType").GetString() == "PAYMENT_REQUEST");
        await TenantScenario.Ok(ActAsync(chief, "PAYMENT_REQUEST", pr.Id, "APPROVE", "Đồng ý chi"), Ok);
        pr = await TenantScenario.Ok(acc.Get($"/api/v1/fin/payment-requests/{pr.Id}"), Ok);
        Assert.Equal("APPROVED", Status(pr));
        // the list (regression: the SELECT and FROM parts were joined without a space)
        var list = await TenantScenario.Ok(acc.Get("/api/v1/fin/payment-requests?status=APPROVED&q=" + Uri.EscapeDataString(pr.Data.GetProperty("requestNo").GetString()!)), Ok);
        Assert.Contains(list.Data.GetProperty("items").EnumerateArray(), x => x.GetProperty("id").GetInt64() == pr.Id);
        var aging = await TenantScenario.Ok(acc.Get("/api/v1/fin/payables/aging"), Ok);
        Assert.Equal(110_000_000m, aging.Data.GetProperty("total").GetDecimal());

        // ------------------------------------------------------------------ cash books; paying: not the author, from a bank account, idempotent
        var bank = await TenantScenario.Ok(acc.Post("/api/v1/fin/cash-accounts", new { accountCode = "TGNH-VCB", accountName = "TGNH Vietcombank", kind = "BANK",
            bankName = "Vietcombank", bankAccountNo = "0071000123456", openingBalance = 500_000_000m, openingDate = Today }), Created);
        var cash = await TenantScenario.Ok(acc.Post("/api/v1/fin/cash-accounts", new { accountCode = "QUY-TM", accountName = "Quỹ tiền mặt", kind = "CASH",
            openingBalance = 0m, openingDate = Today }), Created);
        Assert.Equal("SOD_VIOLATION", (await acc.Post($"/api/v1/fin/payment-requests/{pr.Id}/pay", new { cashAccountId = bank.Id, rowVersion = Rv(pr) })).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await chief.Post($"/api/v1/fin/payment-requests/{pr.Id}/pay", new { cashAccountId = cash.Id, rowVersion = Rv(pr) })).ErrorCode);
        using (var strictApi = Api.WithWebHostBuilder(b => b.UseSetting("Idempotency:Enforce", "true")))
        {
            var strict = new ApiUser(strictApi.CreateClient()) { AccessToken = chief.AccessToken, LegalEntityHeader = chief.LegalEntityHeader };
            var missing = await strict.Post($"/api/v1/fin/payment-requests/{pr.Id}/pay", new { cashAccountId = bank.Id, rowVersion = Rv(pr) });
            Assert.Equal(((HttpStatusCode)428, "IDEMPOTENCY_KEY_REQUIRED"), (missing.Status, missing.ErrorCode));
        }
        chief.IdempotencyKey = "pay-" + Guid.NewGuid().ToString("N");
        var paid = await TenantScenario.Ok(chief.Post($"/api/v1/fin/payment-requests/{pr.Id}/pay", new { cashAccountId = bank.Id, bankReference = "FT26AP01",
            rowVersion = Rv(pr) }), Ok);
        var replay = await TenantScenario.Ok(chief.Post($"/api/v1/fin/payment-requests/{pr.Id}/pay", new { cashAccountId = bank.Id, bankReference = "FT26AP01",
            rowVersion = Rv(pr) }), Ok);   // replayed, not paid twice
        chief.IdempotencyKey = null;
        Assert.Equal("PAID", Status(paid));
        var payment = Assert.Single(paid.Data.GetProperty("payments").EnumerateArray());
        Assert.Equal(payment.GetProperty("id").GetInt64(), Assert.Single(replay.Data.GetProperty("payments").EnumerateArray()).GetProperty("id").GetInt64());
        var paymentId = payment.GetProperty("id").GetInt64();
        var paymentNo = payment.GetProperty("paymentNo").GetString()!;
        Assert.StartsWith("UNC", paymentNo);
        Assert.False(payment.GetProperty("posting").GetProperty("ruleConfigured").GetBoolean());   // no rule ⇒ no journal draft (said in the UI)
        Assert.Equal(0m, (await TenantScenario.Ok(acc.Get("/api/v1/fin/payables/aging"), Ok)).Data.GetProperty("total").GetDecimal());
        var book = await TenantScenario.Ok(acc.Get($"/api/v1/fin/cash-accounts/{bank.Id}/book"), Ok);
        Assert.Equal((500_000_000m, 110_000_000m, 390_000_000m), (book.Data.GetProperty("openingBalance").GetDecimal(),
            book.Data.GetProperty("totalOut").GetDecimal(), book.Data.GetProperty("closingBalance").GetDecimal()));
        // four eyes in the database too: approver = author is refused
        await db.AsTenantAdminAsync(tenantId, [t.LegalEntityId], async c =>
        {
            var e = await Assert.ThrowsAsync<SqlException>(() => c.ExecuteAsync("UPDATE fin.PaymentRequest SET ApprovedBy = CreatedBy WHERE Id = @Id;", new { pr.Id }));
            Assert.Equal(547, e.Number);
            return 0;
        });

        // ------------------------------------------------------------------ plan vs actual
        var pa = await TenantScenario.Ok(chief.Get("/api/v1/rpt/cash-flow/plan-actual"), Ok);
        Assert.True(pa.Data.GetProperty("actualVisible").GetBoolean());
        Assert.False(pa.Data.GetProperty("planInVisible").GetBoolean());   // no col.schedule.view
        var month = pa.Data.GetProperty("months").EnumerateArray().Single(m => m.GetProperty("month").GetString() == BusinessToday.ToString("yyyy-MM"));
        Assert.Equal(110_000_000m, month.GetProperty("actualOut").GetDecimal());

        // ------------------------------------------------------------------ bank statement: suggested, confirmed by a person; re-import skipped
        var d = BusinessToday.ToString("dd/MM/yyyy");
        var csv = Encoding.UTF8.GetBytes($"Sao kê tài khoản 0071000123456\nNgày,Nội dung,Số tham chiếu,Ghi nợ,Ghi có,Số dư\n" +
            $"{d},\"Thanh toan {paymentNo} cong ty AP\",FT26AP01,110.000.000,,390.000.000\n{d},Lai tien gui,,,\"5,000,000\",395.000.000\n");
        Assert.Equal("FORBIDDEN", (await chief.Upload($"/api/v1/fin/cash-accounts/{bank.Id}/statements", "sk.csv", csv)).ErrorCode);
        var st = await TenantScenario.Ok(acc.Upload($"/api/v1/fin/cash-accounts/{bank.Id}/statements", "sk.csv", csv), Created);
        Assert.Equal((2, 0), (st.Data.GetProperty("imported").GetInt32(), st.Data.GetProperty("duplicates").GetInt32()));
        var lines = st.Data.GetProperty("statement").GetProperty("lines").EnumerateArray().ToList();
        Assert.Equal(("OUT", "SUGGESTED", "PAYMENT", paymentId), (lines[0].GetProperty("direction").GetString(), lines[0].GetProperty("matchStatus").GetString(),
            lines[0].GetProperty("suggestedKind").GetString(), lines[0].GetProperty("suggestedId").GetInt64()));
        Assert.Equal(("IN", 5_000_000m, "UNMATCHED"), (lines[1].GetProperty("direction").GetString(), lines[1].GetProperty("amount").GetDecimal(),
            lines[1].GetProperty("matchStatus").GetString()));
        var again = await TenantScenario.Ok(acc.Upload($"/api/v1/fin/cash-accounts/{bank.Id}/statements", "sk.csv", csv), Ok);
        Assert.Equal((0, 2), (again.Data.GetProperty("imported").GetInt32(), again.Data.GetProperty("duplicates").GetInt32()));
        var l0 = lines[0].GetProperty("id").GetInt64();
        var l1 = lines[1].GetProperty("id").GetInt64();
        Assert.Equal("FIN_MATCH_DIRECTION", (await acc.Post($"/api/v1/fin/statement-lines/{l1}/confirm", new { kind = "PAYMENT", documentId = paymentId })).ErrorCode);
        var matched = await TenantScenario.Ok(acc.Post($"/api/v1/fin/statement-lines/{l0}/confirm", new { }), Ok);
        Assert.Equal(("MATCHED", paymentId, paymentNo), (matched.Data.GetProperty("matchStatus").GetString(), matched.Data.GetProperty("matchedId").GetInt64(),
            matched.Data.GetProperty("documentNo").GetString()));
        Assert.Equal("INVALID_TRANSITION", (await acc.Post($"/api/v1/fin/statement-lines/{l0}/confirm", new { })).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await acc.Post($"/api/v1/fin/statement-lines/{l1}/ignore", new { })).ErrorCode);
        Assert.Equal("IGNORED", (await TenantScenario.Ok(acc.Post($"/api/v1/fin/statement-lines/{l1}/ignore", new { reason = "Lãi tiền gửi – kế toán ghi riêng" }),
            Ok)).Data.GetProperty("matchStatus").GetString());

        // ------------------------------------------------------------------ journal: nothing without a rule; a DRAFT through the accountants' rule
        async Task<long> Account(string code, string type, string side) => (await TenantScenario.Ok(acc.Post("/api/v1/gl/accounts", new { accountCode = code,
            accountName = $"TK {code}", accountType = type, normalBalance = side }), Created)).Id;
        var period = await TenantScenario.Ok(acc.Post("/api/v1/gl/periods", new { periodCode = BusinessToday.ToString("yyyy-MM") }), Created);
        var none = await TenantScenario.Ok(acc.Post("/api/v1/gl/auto-entries", new { periodId = period.Id }), Ok);
        Assert.Contains(none.Data.GetProperty("missingRules").EnumerateArray(), m => m.GetProperty("sourceType").GetString() == "SUPPLIER_PAYMENT"
            && m.GetProperty("variant").GetString() == "BANK_TRANSFER");
        await TenantScenario.Ok(acc.Post("/api/v1/gl/posting-rules", new { sourceType = "SUPPLIER_PAYMENT", variant = "BANK_TRANSFER",
            debitAccountId = await Account("331", "LIABILITY", "CREDIT"), creditAccountId = await Account("112", "ASSET", "DEBIT") }), Created);
        var run = await TenantScenario.Ok(acc.Post("/api/v1/gl/auto-entries", new { periodId = period.Id }), Ok);
        var entryId = Assert.Single(run.Data.GetProperty("entryIds").EnumerateArray()).GetInt64();
        var entry = await TenantScenario.Ok(acc.Get($"/api/v1/gl/entries/{entryId}"), Ok);
        Assert.Equal(("DRAFT", 110_000_000m), (Status(entry), entry.Data.GetProperty("totalDebit").GetDecimal()));
        var posting = (await TenantScenario.Ok(acc.Get($"/api/v1/fin/payment-requests/{pr.Id}"), Ok)).Data.GetProperty("payments")[0].GetProperty("posting");
        Assert.True(posting.GetProperty("ruleConfigured").GetBoolean());

        // ------------------------------------------------------------------ reversal: a reason, the request back to APPROVED, the invoice open again
        Assert.Equal("VALIDATION_ERROR", (await chief.Post($"/api/v1/fin/payments/{paymentId}/reverse", new { })).ErrorCode);
        var reversed = await TenantScenario.Ok(chief.Post($"/api/v1/fin/payments/{paymentId}/reverse", new { reason = "Ngân hàng trả lại lệnh chuyển" }), Ok);
        Assert.Equal(("APPROVED", "REVERSED"), (Status(reversed), reversed.Data.GetProperty("payments")[0].GetProperty("status").GetString()));
        Assert.Equal(110_000_000m, (await TenantScenario.Ok(acc.Get("/api/v1/fin/payables/aging"), Ok)).Data.GetProperty("total").GetDecimal());
        var ledger = await TenantScenario.Ok(acc.Get($"/api/v1/fin/payables/suppliers/{sup.Id}/ledger"), Ok);
        Assert.Equal(["INVOICE", "PAYMENT", "PAYMENT_REVERSAL"], ledger.Data.GetProperty("lines").EnumerateArray().Select(x => x.GetProperty("kind").GetString()));
        Assert.Equal(110_000_000m, ledger.Data.GetProperty("closingBalance").GetDecimal());

        // ------------------------------------------------------------------ budget check BLOCK: no approved budget for the code ⇒ not submitted
        Assert.Equal("FORBIDDEN", (await acc.Put("/api/v1/fin/settings", new { budgetCheck = "BLOCK" })).ErrorCode);
        await TenantScenario.Ok(chief.Put("/api/v1/fin/settings", new { budgetCheck = "BLOCK", matchTolerancePct = 2m }), Ok);
        var adv = await TenantScenario.Ok(acc.Post("/api/v1/fin/payment-requests", new { payeeType = "SUPPLIER", supplierId = sup.Id, projectId = project,
            costCode = "XD.KHAC", purpose = "Tạm ứng", method = "CASH", amount = 1_000_000m }), Created);
        Assert.Equal("FIN_BUDGET_EXCEEDED", (await acc.Post($"/api/v1/fin/payment-requests/{adv.Id}/submit", new { rowVersion = Rv(adv) })).ErrorCode);

        // ------------------------------------------------------------------ RLS: another tenant sees none of it
        var t2 = await TenantScenario.CreateAsync(db, Api);
        var tenant2 = await TenantIdAsync(t2.Code);
        Assert.Equal(0, await db.AsTenantAdminAsync(tenant2, [t2.LegalEntityId], c => c.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM fin.PaymentRequest WHERE Id = @Id;", new { pr.Id })));
        Assert.NotEqual(HttpStatusCode.OK, (await t2.Admin.Get($"/api/v1/fin/payment-requests/{pr.Id}")).Status);
        Assert.Equal("FORBIDDEN", (await viewer.Get("/api/v1/fin/payables/aging")).ErrorCode);
    }

    [SkippableFact]
    public async Task Customer_refund_is_approved_by_another_person_and_paid_through_a_payment_request_to_the_approved_account()
    {
        Skip.IfNot(db.Available, Skip_);
        var (t, tenantId, _, _, _, _, _, _, project, _, _, _, custA, _) = await ArrangeAsync(1);
        var clerkRole = await RoleAsync(t, "RF_CLERK", "fin.refund.request", "fin.payment.view", "fin.payment.request");
        var chiefRole = await RoleAsync(t, "RF_CHIEF", "fin.payment.view", "fin.refund.approve", "fin.payment.approve", "fin.payment.execute", "fin.cash.view",
            "fin.cash.manage");
        foreach (var (code, type) in new[] { ("RFWF", "CUSTOMER_REFUND"), ("PAYWF", "PAYMENT_REQUEST") })
            await TenantScenario.Ok(t.Admin.Post("/api/v1/wf/definitions", new { workflowCode = code, workflowName = code, documentType = type, variant = "STANDARD",
                priority = 0, steps = new[] { new { stepNo = 1, stepName = "Kế toán trưởng", approvalMode = "ANY", approverType = "ROLE", approverRoleId = chiefRole } } }),
                Created);
        var clerk = await UserWithRoleAsync(t, "rfclerk", clerkRole);
        var chief = await UserWithRoleAsync(t, "rfchief", chiefRole);
        await chief.StepUp(TenantScenario.NewPassword);

        // a deal of customer A with 300M confirmed (seeded: the collection flow itself is tested elsewhere)
        var sfx = Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var tx = await db.AsTenantAdminAsync(tenantId, [t.LegalEntityId], c => c.ExecuteScalarAsync<long>("""
            DECLARE @sub bigint, @pt bigint, @prop bigint, @u bigint, @tx bigint;
            SELECT TOP 1 @u = Id FROM core.AppUser WHERE TenantId = @t ORDER BY Id;
            INSERT prj.Subdivision (TenantId, LegalEntityId, ProjectId, SubdivisionCode, SubdivisionName, SubdivisionType)
                VALUES (@t, @le, @p, 'RF' + @sfx, N'Khu hoàn tiền', 'ZONE'); SET @sub = SCOPE_IDENTITY();
            INSERT prop.PropertyType (TenantId, TypeCode, TypeName, Category, IsResidential, DefaultAreaBasis)
                VALUES (@t, 'RF' + @sfx, N'Căn hộ', 'APARTMENT', 1, 'LUMPSUM'); SET @pt = SCOPE_IDENTITY();
            INSERT prop.Property (TenantId, LegalEntityId, ProjectId, SubdivisionId, PropertyCode, PropertyTypeId, PriceAreaBasis)
                VALUES (@t, @le, @p, @sub, 'RF' + @sfx, @pt, 'LUMPSUM'); SET @prop = SCOPE_IDENTITY();
            INSERT sal.[Transaction] (TenantId, LegalEntityId, TransactionNo, ProjectId, SubdivisionId, PropertyId, PrimaryCustomerId, SalesChannel,
                SalesUserId, Status, IsActive, StatusChangedAt)
                VALUES (@t, @le, 'GDRF' + @sfx, @p, @sub, @prop, @cust, 'DIRECT', @u, 'DEPOSITED', 1, SYSUTCDATETIME()); SET @tx = SCOPE_IDENTITY();
            INSERT pay.ReceiptVoucher (TenantId, LegalEntityId, ReceiptNo, TransactionId, ProjectId, PayerCustomerId, ReceiptChannel, ReceivedDate, Amount,
                AllocatedAmount, CurrencyCode, BankReference, Status, ConfirmedBy, ConfirmedAt)
                VALUES (@t, @le, 'PTRF' + @sfx, @tx, @p, @cust, 'BANK_TRANSFER', CAST(SYSUTCDATETIME() AS date), 300000000, 0, 'VND', 'FTRF' + @sfx,
                    'CONFIRMED', @u, SYSUTCDATETIME());
            SELECT @tx;
            """, new { t = tenantId, le = t.LegalEntityId, p = project, cust = custA, sfx }));

        object Refund(decimal amount) => new { customerId = custA, transactionId = tx, reasonType = "CANCELLATION", reason = "Khách hủy giao dịch theo biên bản thanh lý",
            amount, method = "BANK_TRANSFER", payeeName = "Nguyễn Văn A", bankName = "ACB", bankAccountNo = "123 456 789", bankAccountName = "NGUYEN VAN A" };
        Assert.Equal("FORBIDDEN", (await chief.Post("/api/v1/fin/refunds", Refund(1m))).ErrorCode);
        Assert.Equal("FIN_REFUND_EXCEEDS_RECEIVED", (await clerk.Post("/api/v1/fin/refunds", Refund(300_000_001m))).ErrorCode);
        var rf = await TenantScenario.Ok(clerk.Post("/api/v1/fin/refunds", Refund(100_000_000m)), Created);
        Assert.Equal(("DRAFT", "123456789", 300_000_000m), (Status(rf), rf.Data.GetProperty("bankAccountNo").GetString(),
            rf.Data.GetProperty("receivedForTransaction").GetDecimal()));
        Assert.Equal("FIN_REFUND_EXCEEDS_RECEIVED", (await clerk.Post("/api/v1/fin/refunds", Refund(200_000_001m))).ErrorCode);   // other live refunds count
        object Pay(string? account = null) => new { payeeType = "CUSTOMER", refundId = rf.Id, purpose = "Hoàn tiền khách hủy", method = "BANK_TRANSFER",
            payeeBankAccountNo = account };
        Assert.Equal("FIN_REFUND_NOT_APPROVED", (await clerk.Post("/api/v1/fin/payment-requests", Pay())).ErrorCode);
        rf = await TenantScenario.Ok(clerk.Post($"/api/v1/fin/refunds/{rf.Id}/submit", new { rowVersion = Rv(rf) }), Ok);
        await TenantScenario.Ok(ActAsync(chief, "CUSTOMER_REFUND", rf.Id, "APPROVE", "Đúng biên bản"), Ok);
        rf = await TenantScenario.Ok(clerk.Get($"/api/v1/fin/refunds/{rf.Id}"), Ok);
        Assert.Equal("APPROVED", Status(rf));

        Assert.Equal("FIN_PAYEE_BANK_MISMATCH", (await clerk.Post("/api/v1/fin/payment-requests", Pay("999999999"))).ErrorCode);
        var pr = await TenantScenario.Ok(clerk.Post("/api/v1/fin/payment-requests", Pay("123456789")), Created);
        Assert.Equal((100_000_000m, "Nguyễn Văn A"), (pr.Data.GetProperty("amount").GetDecimal(), pr.Data.GetProperty("payeeName").GetString()));
        pr = await TenantScenario.Ok(clerk.Post($"/api/v1/fin/payment-requests/{pr.Id}/submit", new { rowVersion = Rv(pr) }), Ok);
        await TenantScenario.Ok(ActAsync(chief, "PAYMENT_REQUEST", pr.Id, "APPROVE", "Chi"), Ok);
        pr = await TenantScenario.Ok(chief.Get($"/api/v1/fin/payment-requests/{pr.Id}"), Ok);
        var bank = await TenantScenario.Ok(chief.Post("/api/v1/fin/cash-accounts", new { accountCode = "TGNH-ACB", accountName = "TGNH ACB", kind = "BANK",
            bankName = "ACB", bankAccountNo = "88889999", openingBalance = 200_000_000m, openingDate = Today }), Created);
        await TenantScenario.Ok(chief.Post($"/api/v1/fin/payment-requests/{pr.Id}/pay", new { cashAccountId = bank.Id, rowVersion = Rv(pr) }), Ok);
        rf = await TenantScenario.Ok(clerk.Get($"/api/v1/fin/refunds/{rf.Id}"), Ok);
        Assert.Equal(("PAID", 100_000_000m), (Status(rf), rf.Data.GetProperty("paid").GetDecimal()));
        // the database refuses an approval by the author
        await db.AsTenantAdminAsync(tenantId, [t.LegalEntityId], async c =>
        {
            var e = await Assert.ThrowsAsync<SqlException>(() => c.ExecuteAsync("UPDATE fin.Refund SET ApprovedBy = CreatedBy WHERE Id = @Id;", new { rf.Id }));
            Assert.Equal(547, e.Number);
            return 0;
        });
    }
}
