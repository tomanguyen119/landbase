using System.Net;
using Dapper;
using Microsoft.Data.SqlClient;
using LandBase.Platform.Abstractions;

namespace LandBase.IntegrationTests;

/// <summary>
/// Vendor portal slice 2 (ADR-075): a supplier answers its own issued orders once (confirm with an optional promised date / decline with a
/// reason) and submits invoices with a PDF/XML file (declared amounts, malware scanned, duplicates refused); procurement reviews them with
/// pur.invoice.review. Another supplier's order is a 404, the vendor never reaches internal routes, and nothing is posted to the ledger.
/// </summary>
public sealed partial class SalesTests
{
    [SkippableFact]
    public async Task Vendor_confirms_or_declines_own_orders_and_submits_invoices_reviewed_by_procurement_without_posting()
    {
        Skip.IfNot(db.Available, Skip_);
        var (t, _, _, _, _, _, _, _, project, _, _, _, _, _) = await ArrangeAsync(1);
        var tenantId = await TenantIdAsync(t.Code);
        var buyerRole = await RoleAsync(t, "PUR_BUYER2", "prj.project.view", "pur.supplier.view", "pur.supplier.manage", "pur.request.view", "pur.request.create",
            "pur.order.create", "pur.receipt.manage");
        var headRole = await RoleAsync(t, "PUR_HEAD2", "prj.project.view", "pur.supplier.view", "pur.request.view", "pur.request.approve", "pur.order.issue");
        var reviewRole = await RoleAsync(t, "PUR_INV_REVIEW", "prj.project.view", "pur.request.view", "pur.invoice.review", "doc.document.view");
        await TenantScenario.Ok(t.Admin.Post("/api/v1/wf/definitions", new { workflowCode = "PURREQ2", workflowName = "Duyệt đề nghị mua", documentType = "PURCHASE_REQUEST",
            variant = "STANDARD", priority = 0,
            steps = new[] { new { stepNo = 1, stepName = "Trưởng mua hàng", approvalMode = "ANY", approverType = "ROLE", approverRoleId = headRole } } }), Created);
        var buyer = await UserWithRoleAsync(t, "vpbuyer", buyerRole);
        var head = await UserWithRoleAsync(t, "vphead", headRole);
        var reviewer = await UserWithRoleAsync(t, "vpreview", reviewRole);
        await head.StepUp(TenantScenario.NewPassword);

        // Two suppliers, one approved request, an issued order for each and a draft order for A.
        var supA = await TenantScenario.Ok(buyer.Post("/api/v1/pur/suppliers", new { supplierCode = "NCCA", supplierName = "Công ty Thép A", taxCode = "0109990001" }), Created);
        var supB = await TenantScenario.Ok(buyer.Post("/api/v1/pur/suppliers", new { supplierCode = "NCCB", supplierName = "Công ty Cát B", taxCode = "0109990002" }), Created);
        var items = new[] { new { description = "Thép D16", unit = "tấn", quantity = 20m, unitPrice = 15_000_000m } };
        var req = await TenantScenario.Ok(buyer.Post("/api/v1/pur/requests", new { projectId = project, title = "Vật tư", lines = items }), Created);
        req = await TenantScenario.Ok(buyer.Post($"/api/v1/pur/requests/{req.Id}/submit", new { rowVersion = Rv(req) }), Ok);
        await TenantScenario.Ok(ActAsync(head, "PURCHASE_REQUEST", req.Id, "APPROVE", "Đồng ý"), Ok);
        object Lines(decimal qty) => new[] { new { description = "Thép D16", unit = "tấn", quantity = qty, unitPrice = 15_000_000m } };
        async Task<ApiUser.Result> IssuedAsync(long supplierId, decimal qty)
        {
            var o = await TenantScenario.Ok(buyer.Post("/api/v1/pur/orders", new { requestId = req.Id, supplierId, vatAmount = 1_500_000m * qty, lines = Lines(qty) }), Created);
            return await TenantScenario.Ok(head.Post($"/api/v1/pur/orders/{o.Id}/issue", new { rowVersion = Rv(o) }), Ok);
        }
        var poA = await IssuedAsync(supA.Id, 5m);
        var poB = await IssuedAsync(supB.Id, 5m);
        var draftA = await TenantScenario.Ok(buyer.Post("/api/v1/pur/orders", new { requestId = req.Id, supplierId = supA.Id, lines = Lines(2m) }), Created);

        var userAdmin = await UserWithRoleAsync(t, "vpuseradm", await RoleAsync(t, "USER_ADMIN2", "core.user.view", "core.user.manage"));
        await userAdmin.StepUp(TenantScenario.NewPassword);
        foreach (var (name, sup) in new[] { ("ncc.a", supA), ("ncc.b", supB) })
            await TenantScenario.Ok(userAdmin.Post("/api/v1/core/portal-users", new { userType = "VENDOR", partnerId = sup.Id, userName = name,
                email = $"{name}@example.test", fullName = name, initialPassword = TenantScenario.Password, legalEntityIds = new[] { t.LegalEntityId } }), Created);
        var vA = await t.SignInAsync(Api, "ncc.a");
        var vB = await t.SignInAsync(Api, "ncc.b");

        // ------------------------------------------------------------------ only own, issued orders; another supplier's order is a 404
        var list = (await TenantScenario.Ok(vA.Get("/api/v1/vendor/me/orders"), Ok)).Data;
        Assert.Equal(poA.Id, Assert.Single(list.EnumerateArray()).GetProperty("id").GetInt64());
        Assert.Equal(HttpStatusCode.NotFound, (await vA.Get($"/api/v1/vendor/me/orders/{poB.Id}")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await vA.Get($"/api/v1/vendor/me/orders/{draftA.Id}")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await vA.Post($"/api/v1/vendor/me/orders/{poB.Id}/confirm", new { })).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await vA.Post($"/api/v1/vendor/me/orders/{draftA.Id}/confirm", new { })).Status);
        var detail = (await TenantScenario.Ok(vA.Get($"/api/v1/vendor/me/orders/{poA.Id}"), Ok)).Data;
        Assert.True(detail.GetProperty("canRespond").GetBoolean());
        Assert.True(detail.GetProperty("canInvoice").GetBoolean());

        // ------------------------------------------------------------------ confirm / decline: decline needs a reason; a response is final
        Assert.Equal("VALIDATION_ERROR", (await vA.Post($"/api/v1/vendor/me/orders/{poA.Id}/decline", new { reason = "" })).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await vA.Post($"/api/v1/vendor/me/orders/{poA.Id}/confirm",
            new { promisedDate = BusinessToday.AddDays(-1).ToString("yyyy-MM-dd") })).ErrorCode);
        var promised = BusinessToday.AddDays(10).ToString("yyyy-MM-dd");
        detail = (await TenantScenario.Ok(vA.Post($"/api/v1/vendor/me/orders/{poA.Id}/confirm", new { promisedDate = promised, note = "Giao 2 đợt" }), Ok)).Data;
        Assert.Equal(("CONFIRMED", promised, false), (detail.GetProperty("response").GetProperty("response").GetString(),
            detail.GetProperty("response").GetProperty("promisedDate").GetString(), detail.GetProperty("canRespond").GetBoolean()));
        var again = await vA.Post($"/api/v1/vendor/me/orders/{poA.Id}/decline", new { reason = "Đổi ý, hết hàng" });
        Assert.Equal((HttpStatusCode.Conflict, "PUR_VENDOR_ALREADY_RESPONDED"), (again.Status, again.ErrorCode));
        Assert.Equal("PUR_VENDOR_ALREADY_RESPONDED", (await vA.Post($"/api/v1/vendor/me/orders/{poA.Id}/confirm", new { })).ErrorCode);
        Assert.Equal("CONFIRMED", (await TenantScenario.Ok(vA.Get("/api/v1/vendor/me/orders"), Ok)).Data[0].GetProperty("vendorResponse").GetString());
        await TenantScenario.Ok(vB.Post($"/api/v1/vendor/me/orders/{poB.Id}/decline", new { reason = "Không đủ năng lực giao đúng hạn" }), Ok);
        // The order itself is untouched (status, amounts, lines) and the buyer / issuer are told.
        var poBNow = await TenantScenario.Ok(buyer.Get($"/api/v1/pur/orders/{poB.Id}"), Ok);
        Assert.Equal(("ISSUED", Rv(poB), 82_500_000m), (Status(poBNow), Rv(poBNow), poBNow.Data.GetProperty("totalAmount").GetDecimal()));
        foreach (var u in new[] { buyer, head })
        {
            var inbox = (await TenantScenario.Ok(u.Get("/api/v1/me/notifications"), Ok)).Data.GetProperty("items").EnumerateArray().ToList();
            Assert.Contains(inbox, n => n.GetProperty("category").GetString() == "PURCHASE_VENDOR" && n.GetProperty("entityId").GetInt64() == poB.Id
                && n.GetProperty("title").GetString()!.Contains("từ chối"));
            Assert.Contains(inbox, n => n.GetProperty("category").GetString() == "PURCHASE_VENDOR" && n.GetProperty("entityId").GetInt64() == poA.Id);
        }

        // ------------------------------------------------------------------ invoices: declared amounts, PDF/XML only, malware scanned, duplicates refused
        Dictionary<string, string> Inv(long orderId, string no, decimal before = 75_000_000m, decimal vat = 7_500_000m, decimal? total = null) => new()
        {
            ["orderId"] = orderId.ToString(), ["invoiceNo"] = no, ["invoiceDate"] = Today, ["amountBeforeTax"] = before.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["vatAmount"] = vat.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["totalAmount"] = (total ?? before + vat).ToString(System.Globalization.CultureInfo.InvariantCulture),
        };
        var pdf = DocumentTests.Pdf("hoa don");
        var xml = System.Text.Encoding.UTF8.GetBytes("<?xml version=\"1.0\" encoding=\"UTF-8\"?><HDon><TTChung><SHDon>2</SHDon></TTChung></HDon>");
        const string Invoices = "/api/v1/vendor/me/invoices";
        Assert.Equal("VALIDATION_ERROR", (await vA.Upload(Invoices, "hd.pdf", pdf, Inv(poA.Id, "0000001", total: 1m))).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await vA.Upload(Invoices, "hd.pdf", pdf, Inv(poA.Id, "0000001", before: 10.5m, vat: 0))).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await vA.Upload(Invoices, "hd.pdf", pdf, new Dictionary<string, string>(Inv(poA.Id, "0000001")) { ["invoiceDate"] =
            BusinessToday.AddDays(1).ToString("yyyy-MM-dd") })).ErrorCode);
        Assert.Equal(HttpStatusCode.NotFound, (await vA.Upload(Invoices, "hd.pdf", pdf, Inv(poB.Id, "0000001"))).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await vA.Upload(Invoices, "hd.pdf", pdf, Inv(draftA.Id, "0000001"))).Status);
        Assert.Equal("DOC_FILE_TYPE_NOT_ALLOWED", (await vA.Upload(Invoices, "hd.docx", DocumentTests.Docx(), Inv(poA.Id, "0000001"))).ErrorCode);
        Assert.Equal("DOC_FILE_TYPE_NOT_ALLOWED", (await vA.Upload(Invoices, "hd.xml", System.Text.Encoding.UTF8.GetBytes(
            "<?xml version=\"1.0\"?><!DOCTYPE x [<!ENTITY a \"b\">]><x>&a;</x>"), Inv(poA.Id, "0000001"))).ErrorCode);
        Assert.Equal("DOC_FILE_TYPE_NOT_ALLOWED", (await vA.Upload(Invoices, "hd.pdf", xml, Inv(poA.Id, "0000001"))).ErrorCode);
        Assert.Equal("DOC_MALWARE_DETECTED", (await vA.Upload(Invoices, "hd.pdf", DocumentTests.Pdf(FakeClamd.Eicar), Inv(poA.Id, "0000001"))).ErrorCode);
        var inv1 = await TenantScenario.Ok(vA.Upload(Invoices, "hd-0000001.pdf", pdf, Inv(poA.Id, "0000001")), Created);
        Assert.Equal(("SUBMITTED", 82_500_000m), (Status(inv1), inv1.Data.GetProperty("totalAmount").GetDecimal()));
        var inv2 = await TenantScenario.Ok(vA.Upload(Invoices, "hd-0000002.xml", xml, Inv(poA.Id, "0000002", 1_000_000m, 0m)), Created);
        var dup = await vA.Upload(Invoices, "hd.pdf", pdf, Inv(poA.Id, "0000001"));
        Assert.Equal((HttpStatusCode.Conflict, "PUR_INVOICE_DUPLICATE"), (dup.Status, dup.ErrorCode));
        // The number is unique per supplier: supplier B may use the same number on its own order.
        await TenantScenario.Ok(vB.Upload(Invoices, "b.pdf", pdf, Inv(poB.Id, "0000001")), Created);
        Assert.Equal(2, (await TenantScenario.Ok(vA.Get(Invoices), Ok)).Data.GetArrayLength());
        Assert.Equal(1, (await TenantScenario.Ok(vB.Get(Invoices), Ok)).Data.GetArrayLength());

        // ------------------------------------------------------------------ the vendor never reaches internal routes
        Assert.Equal("USER_TYPE_FORBIDDEN", (await vA.Get($"/api/v1/pur/orders/{poA.Id}/vendor-activity")).ErrorCode);
        Assert.Equal("USER_TYPE_FORBIDDEN", (await vA.Post($"/api/v1/pur/supplier-invoices/{inv1.Id}/accept", new { rowVersion = "1" })).ErrorCode);
        Assert.Equal("USER_TYPE_FORBIDDEN", (await buyer.Get(Invoices)).ErrorCode);

        // ------------------------------------------------------------------ internal review: needs pur.invoice.review; reject needs a reason; final
        var act = (await TenantScenario.Ok(buyer.Get($"/api/v1/pur/orders/{poA.Id}/vendor-activity"), Ok)).Data;
        Assert.Equal(("CONFIRMED", 2, false), (act.GetProperty("response").GetProperty("response").GetString(), act.GetProperty("invoices").GetArrayLength(),
            act.GetProperty("canReview").GetBoolean()));
        var first = act.GetProperty("invoices").EnumerateArray().Single(i => i.GetProperty("invoiceNo").GetString() == "0000001");
        var firstRv = first.GetProperty("rowVersion").GetString();
        Assert.Equal("FORBIDDEN", (await buyer.Post($"/api/v1/pur/supplier-invoices/{inv1.Id}/accept", new { rowVersion = firstRv })).ErrorCode);
        act = (await TenantScenario.Ok(reviewer.Get($"/api/v1/pur/orders/{poA.Id}/vendor-activity"), Ok)).Data;
        Assert.True(act.GetProperty("canReview").GetBoolean());
        // The invoice file is an ordinary INTERNAL finance document the reviewer can open.
        var doc = await TenantScenario.Ok(reviewer.Get($"/api/v1/doc/documents/{first.GetProperty("documentId").GetInt64()}"), Ok);
        Assert.Equal(("FINANCE", "CLEAN"), (doc.Data.GetProperty("category").GetString(), doc.Data.GetProperty("versions")[0].GetProperty("scanStatus").GetString()));
        Assert.Equal("VALIDATION_ERROR", (await reviewer.Post($"/api/v1/pur/supplier-invoices/{inv1.Id}/reject", new { rowVersion = firstRv })).ErrorCode);
        var rejected = await TenantScenario.Ok(reviewer.Post($"/api/v1/pur/supplier-invoices/{inv1.Id}/reject",
            new { rowVersion = firstRv, reason = "Thiếu chữ ký số trên hóa đơn" }), Ok);
        Assert.Equal("REJECTED", Status(rejected));
        Assert.Equal("PUR_INVOICE_REVIEWED", (await reviewer.Post($"/api/v1/pur/supplier-invoices/{inv1.Id}/accept", new { rowVersion = Rv(rejected) })).ErrorCode);
        var second = act.GetProperty("invoices").EnumerateArray().Single(i => i.GetProperty("invoiceNo").GetString() == "0000002");
        var accepted = await TenantScenario.Ok(reviewer.Post($"/api/v1/pur/supplier-invoices/{inv2.Id}/accept",
            new { rowVersion = second.GetProperty("rowVersion").GetString() }), Ok);
        Assert.Equal("ACCEPTED", Status(accepted));
        // The vendor sees the outcome; a rejected number may be submitted again, an accepted one may not.
        var mine = (await TenantScenario.Ok(vA.Get(Invoices), Ok)).Data.EnumerateArray().ToList();
        Assert.Contains(mine, i => i.GetProperty("status").GetString() == "REJECTED" && i.GetProperty("reviewReason").GetString() == "Thiếu chữ ký số trên hóa đơn");
        await TenantScenario.Ok(vA.Upload(Invoices, "hd-0000001-lai.pdf", pdf, Inv(poA.Id, "0000001")), Created);
        Assert.Equal("PUR_INVOICE_DUPLICATE", (await vA.Upload(Invoices, "hd.xml", xml, Inv(poA.Id, "0000002", 1_000_000m, 0m))).ErrorCode);

        // ------------------------------------------------------------------ nothing reaches the ledger; the order is unchanged
        await using (var rt = new SqlConnection(db.RuntimeConnectionString))
        {
            await rt.OpenAsync();
            await rt.ExecuteAsync($"EXEC {SqlCompat.SetSessionContextProcedure} N'TenantId', @tenantId; EXEC {SqlCompat.SetSessionContextProcedure} N'LegalEntityIds', @le;",
                new { tenantId, le = t.LegalEntityId.ToString() });
            Assert.Equal(0, await rt.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM gl.JournalEntry;"));
            Assert.Equal(4, await rt.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM pur.SupplierInvoice;"));
            // The database keeps the review final and what the supplier declared unchangeable; a response is never edited.
            async Task Throws(int number, string sql, object? p = null) =>
                Assert.Equal(number, (await Assert.ThrowsAsync<SqlException>(() => rt.ExecuteAsync(sql, p))).Number);
            await Throws(51751, "UPDATE pur.SupplierInvoice SET Status = 'SUBMITTED' WHERE Id = @Id;", new { inv2.Id });
            await Throws(230, "UPDATE pur.SupplierInvoice SET TotalAmount = 1, AmountBeforeTax = 1, VatAmount = 0 WHERE Id = @Id;", new { inv2.Id });
            await Throws(229, "UPDATE pur.VendorOrderResponse SET Response = 'DECLINED', Note = N'x' WHERE OrderId = @Id;", new { poA.Id });
        }
        var poANow = await TenantScenario.Ok(buyer.Get($"/api/v1/pur/orders/{poA.Id}"), Ok);
        Assert.Equal(("ISSUED", Rv(poA)), (Status(poANow), Rv(poANow)));
    }
}
