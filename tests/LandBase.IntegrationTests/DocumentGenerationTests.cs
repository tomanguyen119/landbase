using System.Net;
using System.Text.Json;
using Dapper;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using Microsoft.Data.SqlClient;
using LandBase.Platform.Abstractions;

namespace LandBase.IntegrationTests;

/// <summary>
/// ADR-085 end-to-end: a .docx merge template for a deposit agreement is uploaded (unknown / sensitive fields and macro files refused), approved
/// through DOC_TEMPLATE by someone other than the uploader and is then frozen; the agreement is previewed and generated for a deposited deal –
/// stored through the documents platform with the template version and the data / file hashes, re-generated as version 2 of the same document,
/// without changing any business status. A template printing personal data needs crm.customer.pii.view at generation time. Another tenant
/// sees nothing.
/// </summary>
public sealed partial class SalesTests
{
    [SkippableFact]
    public async Task Document_generation_from_an_approved_merge_template_is_versioned_hashed_pii_guarded_and_changes_no_status()
    {
        Skip.IfNot(db.Available, Skip_);
        var (t, tenantId, _, _, sales, _, maker, approver, _, tower, units, planId, custA, _) = await ArrangeAsync(1);
        var p1 = units[0];
        await ApproveRuleAsync(maker, approver, t, "SAL_HOLD_POLICY", new { durationHours = 24, maxActivePerSale = 2, allowMoney = false,
            queueEnabled = false, extensionHours = 12, maxExtensions = 1 });
        await ApproveRuleAsync(maker, approver, t, "SAL_QUOTATION_POLICY", new { validityHours = 72 });
        await ApproveRuleAsync(maker, approver, t, "SAL_DISCOUNT_APPROVAL", new { tiers = new object[] { new { maxPct = 2, approverRole = "NONE" } } });
        await ApproveRuleAsync(maker, approver, t, "SAL_DEPOSIT_POLICY", new { basis = "NET_PRICE_EX_VAT", maxPctOfPrice = 10, daysToPay = 7,
            daysToSignContract = 30, requireVerifiedIdentity = false });
        await SetGateAsync(tenantId, t.LegalEntityId, tower, "DEPOSIT");

        var accountingRole = await RoleAsync(t, "ACCOUNTING", "prj.project.view", "sal.transaction.view", "col.schedule.view", "pay.receipt.view",
            "pay.receipt.create", "pay.receipt.confirm");
        var legalRole = await RoleAsync(t, "LEGAL_DOC", "prj.project.view", "sal.transaction.view", "doc.document.view", "doc.document.upload",
            "ctr.template.view", "ctr.template.manage", "doc.template.approve");
        var clerkRole = await RoleAsync(t, "DOC_CLERK", "prj.project.view", "sal.transaction.view", "col.schedule.view", "doc.document.view",
            "doc.document.generate");
        var clerkPiiRole = await RoleAsync(t, "DOC_CLERK_PII", "prj.project.view", "sal.transaction.view", "col.schedule.view", "doc.document.view",
            "doc.document.generate", "crm.customer.view", "crm.customer.pii.view");
        await TenantScenario.Ok(t.Admin.Post("/api/v1/wf/definitions", new { workflowCode = "DOCTPL", workflowName = "Duyệt mẫu tài liệu",
            documentType = "DOC_TEMPLATE", variant = "STANDARD", priority = 0,
            steps = new[] { new { stepNo = 1, stepName = "Pháp chế duyệt", approvalMode = "ANY", approverType = "ROLE", approverRoleId = legalRole } } }),
            Created);
        var cashier = await UserWithRoleAsync(t, "cashier", accountingRole);
        var accountant = await UserWithRoleAsync(t, "accountant", accountingRole);
        var legal = await UserWithRoleAsync(t, "legal", legalRole);
        var legalHead = await UserWithRoleAsync(t, "legalhead", legalRole);
        var clerk = await UserWithRoleAsync(t, "clerk", clerkRole);
        var clerkPii = await UserWithRoleAsync(t, "clerkpii", clerkPiiRole);

        // ------------------------------------------------------------------ a deposited deal
        var h = await TenantScenario.Ok(sales.Post("/api/v1/sal/holds", new { propertyId = p1, customerId = custA }), Created);
        var tx = h.Data.GetProperty("transactionId").GetInt64();
        var q = await TenantScenario.Ok(sales.Post("/api/v1/sal/quotations", new { propertyId = p1, paymentPlanTemplateId = planId, customerId = custA,
            transactionId = tx }), Created);
        var issued = await TenantScenario.Ok(sales.Post($"/api/v1/sal/quotations/{q.Id}/issue", new { rowVersion = Rv(q) }), Ok);
        await TenantScenario.Ok(sales.Post($"/api/v1/sal/quotations/{q.Id}/accept", new { rowVersion = Rv(issued), acceptanceChannel = "IN_PERSON" }), Ok);
        await sales.StepUp(TenantScenario.NewPassword);
        var dep = await TenantScenario.Ok(sales.Post("/api/v1/sal/deposits", new { transactionId = tx, amount = 300_000_000m,
            dueDate = BusinessToday.AddDays(3).ToString("yyyy-MM-dd"), signContractBy = BusinessToday.AddDays(20).ToString("yyyy-MM-dd") }), Created);
        var receipt = await TenantScenario.Ok(cashier.Post("/api/v1/pay/receipts", new { transactionId = tx, receiptChannel = "BANK_TRANSFER",
            receivedDate = Today, amount = 300_000_000m, bankReference = "FT26DOC1" }), Created);
        await accountant.StepUp(TenantScenario.NewPassword);
        await TenantScenario.Ok(accountant.Post($"/api/v1/pay/receipts/{receipt.Id}/confirm"), Ok);
        async Task<(string, string)> Statuses() => (Status(await TenantScenario.Ok(sales.Get($"/api/v1/sal/transactions/{tx}"), Ok)),
            Status(await TenantScenario.Ok(sales.Get($"/api/v1/sal/deposits/{dep.Id}"), Ok)));
        var before = await Statuses();
        Assert.Equal("DEPOSITED", before.Item1);

        // ------------------------------------------------------------------ field reference
        var reference = await TenantScenario.Ok(legal.Get("/api/v1/ctr/document-fields?documentType=DEPOSIT_AGREEMENT"), Ok);
        Assert.Contains(reference.Data.GetProperty("groups").EnumerateArray().SelectMany(g => g.GetProperty("fields").EnumerateArray()),
            f => f.GetProperty("code").GetString() == "buyer.idNumber" && f.GetProperty("pii").GetBoolean());

        // ------------------------------------------------------------------ upload refusals: macros, unknown fields, sensitive custom fields
        Task<ApiUser.Result> UploadTemplate(ApiUser u, string code, string fileName, byte[] file) =>
            u.Upload("/api/v1/ctr/templates/merge", fileName, file, new Dictionary<string, string>
            {
                ["legalEntityId"] = t.LegalEntityId.ToString(), ["templateCode"] = code, ["templateName"] = "Thỏa thuận đặt cọc " + code,
                ["documentType"] = "DEPOSIT_AGREEMENT", ["effectiveFrom"] = Today,
            });
        var body = new[]
        {
            "THỎA THUẬN ĐẶT CỌC – {{legalEntity.name}}",
            "Bên mua: {{buyer.fullName}} – Căn {{property.code}}",
            "Tiền cọc: {{deposit.amount}} đồng ({{deposit.amount.words}})",
            "Ngày lập: {{doc.today}}",
        };
        var macro = await UploadTemplate(legal, "TTDC-M", "mau.docm", MergeDocx(body));
        Assert.Equal((HttpStatusCode.UnsupportedMediaType, "DOCGEN_MACRO_NOT_ALLOWED"), (macro.Status, macro.ErrorCode));
        var unknown = await UploadTemplate(legal, "TTDC-U", "mau.docx", MergeDocx([.. body, "{{buyer.salary}} {{#rows}}{{x}}{{/rows}}"]));
        Assert.Equal("DOCGEN_UNKNOWN_FIELDS", unknown.ErrorCode);
        var unknownList = unknown.Body.GetProperty("error").GetProperty("details").GetProperty("fields").EnumerateArray().Select(x => x.GetString()).ToList();
        Assert.Contains("buyer.salary", unknownList);
        Assert.Contains("#rows", unknownList);
        await TenantScenario.Ok(t.Admin.Post("/api/v1/core/custom-fields/definitions", new { entityType = "CONTRACT", processingPurpose = "Kiểm thử", fieldCode = "HOA_HONG_NOI_BO",
            label = "Hoa hồng nội bộ", dataType = "MONEY", isSensitive = true }), Created);
        var sensitive = await UploadTemplate(legal, "TTDC-S", "mau.docx", MergeDocx([.. body, "{{cf.HOA_HONG_NOI_BO}}"]));
        Assert.Equal("DOCGEN_SENSITIVE_FIELD", sensitive.ErrorCode);
        var broken = await UploadTemplate(legal, "TTDC-B", "mau.docx", "không phải docx"u8.ToArray());
        Assert.Equal("DOCGEN_TEMPLATE_INVALID", broken.ErrorCode);
        // the 5 MB limit: one byte over is 413 DOCGEN_TEMPLATE_TOO_LARGE; exactly 5 MB passes the size check (and is then read as a .docx)
        const int maxTemplateBytes = 5 * 1024 * 1024;
        var tooLarge = await UploadTemplate(legal, "TTDC-L", "mau lon.docx", new byte[maxTemplateBytes + 1]);
        Assert.Equal((HttpStatusCode.RequestEntityTooLarge, "DOCGEN_TEMPLATE_TOO_LARGE"), (tooLarge.Status, tooLarge.ErrorCode));
        Assert.Equal("DOCGEN_TEMPLATE_INVALID", (await UploadTemplate(legal, "TTDC-L", "mau lon.docx", new byte[maxTemplateBytes])).ErrorCode);
        Assert.Equal("DOCGEN_TEMPLATE_NOT_DOCX", (await UploadTemplate(legal, "TTDC-L", "mau.pdf", MergeDocx(body))).ErrorCode);
        Assert.Equal("FORBIDDEN", (await UploadTemplate(clerk, "TTDC-C", "mau.docx", MergeDocx(body))).ErrorCode);

        // ------------------------------------------------------------------ a valid template (fields split across runs, a repeating table row)
        var tpl = await TenantScenario.Ok(UploadTemplate(legal, "TTDC", "Thoa thuan dat coc.docx", MergeDocx(body, splitFirst: true, installmentsTable: true)),
            Created);
        Assert.Equal(("DRAFT", "DEPOSIT_AGREEMENT", false), (Status(tpl), tpl.Data.GetProperty("documentType").GetString(),
            tpl.Data.GetProperty("containsPii").GetBoolean()));
        var used = tpl.Data.GetProperty("mergeFields").GetProperty("fields").EnumerateArray().Select(x => x.GetString()).ToList();
        Assert.Contains("legalEntity.name", used);
        Assert.Contains("deposit.amount.words", used);
        Assert.Equal("DOCGEN_NO_TEMPLATE", (await clerk.Post("/api/v1/ctr/documents/generate",
            new { documentType = "DEPOSIT_AGREEMENT", recordId = tx })).ErrorCode);   // not approved yet

        // preview from a chosen record: the file is returned, nothing is stored
        var preview = await legal.PostRaw($"/api/v1/ctr/templates/{tpl.Id}/preview", new { recordId = tx });
        Assert.Equal(HttpStatusCode.OK, preview.Status);
        Assert.Contains("no-store", preview.Response.Headers.CacheControl?.ToString());
        var previewText = DocxText(preview.Bytes);
        Assert.Contains("Căn A-1201", previewText);
        Assert.Contains("Tiền cọc: 300.000.000 đồng (Ba trăm triệu đồng)", previewText);
        Assert.Equal(HttpStatusCode.Forbidden, (await clerk.PostRaw($"/api/v1/ctr/templates/{tpl.Id}/preview", new { recordId = tx })).Status);

        // ------------------------------------------------------------------ approval: the uploader never gets the task, another legal user approves
        await legal.StepUp(TenantScenario.NewPassword);
        await legalHead.StepUp(TenantScenario.NewPassword);
        await TenantScenario.Ok(legal.Post($"/api/v1/ctr/templates/{tpl.Id}/submit", new { rowVersion = Rv(tpl) }), Ok);
        var legalInbox = await TenantScenario.Ok(legal.Get("/api/v1/wf/tasks?box=inbox"), Ok);
        Assert.DoesNotContain(legalInbox.Data.GetProperty("items").EnumerateArray(),
            x => x.GetProperty("documentType").GetString() == "DOC_TEMPLATE" && x.GetProperty("documentId").GetInt64() == tpl.Id);
        await TenantScenario.Ok(ActAsync(legalHead, "DOC_TEMPLATE", tpl.Id, "APPROVE"), Ok);
        var approved = await TenantScenario.Ok(legal.Get($"/api/v1/ctr/templates/{tpl.Id}"), Ok);
        Assert.Equal("APPROVED", Status(approved));

        // ------------------------------------------------------------------ generation: stored, hashed, version 1 then 2 of the same document
        Assert.Equal("FORBIDDEN", (await sales.Post("/api/v1/ctr/documents/generate", new { documentType = "DEPOSIT_AGREEMENT", recordId = tx })).ErrorCode);
        var g1 = await TenantScenario.Ok(clerk.Post("/api/v1/ctr/documents/generate", new { documentType = "DEPOSIT_AGREEMENT", recordId = tx }), Created);
        Assert.Equal((tpl.Id, 1, 1, false), (g1.Data.GetProperty("templateId").GetInt64(), g1.Data.GetProperty("templateVersionNo").GetInt32(),
            g1.Data.GetProperty("documentVersionNo").GetInt32(), g1.Data.GetProperty("containsPii").GetBoolean()));
        Assert.Equal(64, g1.Data.GetProperty("dataSha256").GetString()!.Length);
        Assert.Equal(64, g1.Data.GetProperty("fileSha256").GetString()!.Length);
        var docId = g1.Data.GetProperty("documentId").GetInt64();
        var g2 = await TenantScenario.Ok(clerk.Post("/api/v1/ctr/documents/generate", new { documentType = "DEPOSIT_AGREEMENT", recordId = tx,
            templateId = tpl.Id }), Created);
        Assert.Equal((docId, 2), (g2.Data.GetProperty("documentId").GetInt64(), g2.Data.GetProperty("documentVersionNo").GetInt32()));
        Assert.Equal(g1.Data.GetProperty("dataSha256").GetString(), g2.Data.GetProperty("dataSha256").GetString());   // same data, same hash
        var listed = await TenantScenario.Ok(clerk.Get($"/api/v1/ctr/documents?documentType=DEPOSIT_AGREEMENT&recordId={tx}"), Ok);
        Assert.Equal(2, listed.Data.GetArrayLength());
        var link = (await TenantScenario.Ok(clerk.Get($"/api/v1/doc/documents/{docId}/download-url"), Ok)).Data;
        Assert.Equal(2, link.GetProperty("versionNo").GetInt32());
        var file = await new ApiUser(Api.CreateClient()).GetRaw(link.GetProperty("url").GetString()!);
        Assert.Equal(HttpStatusCode.OK, file.Status);
        Assert.Equal(g2.Data.GetProperty("fileSha256").GetString(), Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(file.Bytes)),
            StringComparer.OrdinalIgnoreCase);
        var merged = DocxText(file.Bytes);
        Assert.Contains("THỎA THUẬN ĐẶT CỌC – Công ty dự án 1", merged);
        Assert.Contains("Bên mua: Nguyễn Văn An – Căn A-1201", merged);
        Assert.Contains($"Ngày lập: {BusinessToday:dd/MM/yyyy}", merged);
        Assert.DoesNotContain("{{", merged);
        Assert.DoesNotContain("079085000111", merged);   // the template prints no personal data

        // generation changed no business status
        Assert.Equal(before, await Statuses());

        // ------------------------------------------------------------------ a template printing personal data: crm.customer.pii.view at generation
        var piiTpl = await TenantScenario.Ok(UploadTemplate(legal, "TTDC-PII", "mau pii.docx",
            MergeDocx([.. body, "CCCD số {{buyer.idNumber}} cấp ngày {{buyer.idIssuedDate}}"])), Created);
        Assert.True(piiTpl.Data.GetProperty("containsPii").GetBoolean());
        await TenantScenario.Ok(legal.Post($"/api/v1/ctr/templates/{piiTpl.Id}/submit", new { rowVersion = Rv(piiTpl) }), Ok);
        await TenantScenario.Ok(ActAsync(legalHead, "DOC_TEMPLATE", piiTpl.Id, "APPROVE"), Ok);
        var denied = await clerk.Post("/api/v1/ctr/documents/generate", new { documentType = "DEPOSIT_AGREEMENT", recordId = tx, templateId = piiTpl.Id });
        Assert.Equal((HttpStatusCode.Forbidden, "DOCGEN_PII_FORBIDDEN"), (denied.Status, denied.ErrorCode));
        var noStepUp = await clerkPii.Post("/api/v1/ctr/documents/generate", new { documentType = "DEPOSIT_AGREEMENT", recordId = tx, templateId = piiTpl.Id });
        Assert.Equal("STEP_UP_REQUIRED", noStepUp.ErrorCode);   // personal data needs a recent re-authentication
        await clerkPii.StepUp(TenantScenario.NewPassword);
        var gp = await TenantScenario.Ok(clerkPii.Post("/api/v1/ctr/documents/generate", new { documentType = "DEPOSIT_AGREEMENT", recordId = tx,
            templateId = piiTpl.Id }), Created);
        Assert.True(gp.Data.GetProperty("containsPii").GetBoolean());
        var piiDoc = gp.Data.GetProperty("documentId").GetInt64();
        Assert.NotEqual(docId, piiDoc);   // a PII document is a separate (PII-classified) document
        Assert.Equal(HttpStatusCode.NotFound, (await clerk.Get($"/api/v1/doc/documents/{piiDoc}/download-url")).Status);   // PII files are invisible without the permission
        var piiLink = (await TenantScenario.Ok(clerkPii.Get($"/api/v1/doc/documents/{piiDoc}/download-url"), Ok)).Data.GetProperty("url").GetString()!;
        var piiText = DocxText((await new ApiUser(Api.CreateClient()).GetRaw(piiLink)).Bytes);
        Assert.Contains("CCCD số 079085000111 cấp ngày 01/05/2021", piiText);

        // ------------------------------------------------------------------ audit and guards below the application
        await db.AsTenantAdminAsync(tenantId, [t.LegalEntityId], async c =>
        {
            Assert.Equal(3, await c.QuerySingleAsync<int>(
                "SELECT COUNT(*) FROM core.AuditLog WHERE EntityName = 'sal.Transaction' AND EntityId = @tx AND Action = 'GENERATE_DOCUMENT'", new { tx }));
            Assert.Equal(1, await c.QuerySingleAsync<int>(
                "SELECT COUNT(*) FROM core.AuditLog WHERE EntityName = 'crm.Customer' AND EntityId = @custA AND Action = 'PII_USED_IN_DOCUMENT'", new { custA }));
            Assert.Equal(1, await c.QuerySingleAsync<int>(
                "SELECT COUNT(*) FROM core.AuditLog WHERE EntityName = 'ctr.ContractTemplate' AND EntityId = @Id AND Action = 'PREVIEW'", new { tpl.Id }));
            return true;
        });
        await using (var rt = new SqlConnection(db.RuntimeConnectionString))
        {
            await rt.OpenAsync();
            await rt.ExecuteAsync($"EXEC {SqlCompat.SetSessionContextProcedure} N'TenantId', @tenantId; EXEC {SqlCompat.SetSessionContextProcedure} N'LegalEntityIds', @le;",
                new { tenantId, le = t.LegalEntityId.ToString() });
            async Task Throws(int number, string sql, object? p = null) =>
                Assert.Equal(number, (await Assert.ThrowsAsync<SqlException>(() => rt.ExecuteAsync(sql, p))).Number);
            await Throws(230, "UPDATE ctr.ContractTemplate SET MergeFieldsJson = N'{}' WHERE Id = @Id", new { tpl.Id });
            await Throws(229, "UPDATE ctr.GeneratedDocument SET FileName = N'sua.docx' WHERE DocumentId = @docId", new { docId });
            await Throws(229, "DELETE FROM ctr.GeneratedDocument WHERE DocumentId = @docId", new { docId });
            Assert.Equal(1, await rt.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM ctr.GeneratedDocument WHERE DocumentId = @piiDoc", new { piiDoc }));
        }

        // ------------------------------------------------------------------ a payment notice for an installment (record from collection)
        var installment = (await TenantScenario.Ok(clerk.Get($"/api/v1/col/schedules?transactionId={tx}"), Ok)).Data.EnumerateArray().First()
            .GetProperty("installments").EnumerateArray().First();
        Task<ApiUser.Result> UploadNotice(string code, string[] lines) =>
            legal.Upload("/api/v1/ctr/templates/merge", "phieu bao.docx", MergeDocx(lines), new Dictionary<string, string>
            {
                ["legalEntityId"] = t.LegalEntityId.ToString(), ["templateCode"] = code, ["templateName"] = "Phiếu báo thanh toán",
                ["documentType"] = "PAYMENT_NOTICE", ["effectiveFrom"] = Today,
            });
        Assert.Equal("DOCGEN_UNKNOWN_FIELDS", (await UploadNotice("PBTT-X", ["{{handover.planNo}}"])).ErrorCode);   // not a field of this type
        var notice = await TenantScenario.Ok(UploadNotice("PBTT", ["PHIẾU BÁO THANH TOÁN đợt {{notice.seqNo}}: {{notice.installmentName}}",
            "Số tiền: {{notice.amountDue}} đồng – hạn {{notice.dueDate}}", "Thời hạn: {{notice.dueTerm}}", "Căn {{property.code}} – {{buyer.fullName}}"]), Created);
        await TenantScenario.Ok(legal.Post($"/api/v1/ctr/templates/{notice.Id}/submit", new { rowVersion = Rv(notice) }), Ok);
        await TenantScenario.Ok(ActAsync(legalHead, "DOC_TEMPLATE", notice.Id, "APPROVE"), Ok);
        var gn = await TenantScenario.Ok(clerk.Post("/api/v1/ctr/documents/generate", new { documentType = "PAYMENT_NOTICE",
            recordId = installment.GetProperty("id").GetInt64() }), Created);
        Assert.Equal(notice.Id, gn.Data.GetProperty("templateId").GetInt64());
        var noticeLink = (await TenantScenario.Ok(clerk.Get($"/api/v1/doc/documents/{gn.Data.GetProperty("documentId").GetInt64()}/download-url"), Ok))
            .Data.GetProperty("url").GetString()!;
        var noticeText = DocxText((await new ApiUser(Api.CreateClient()).GetRaw(noticeLink)).Bytes);
        Assert.Contains($"Số tiền: {installment.GetProperty("amountDue").GetDecimal().ToString("#,##0", new System.Globalization.CultureInfo("vi-VN"))} đồng", noticeText);
        Assert.Contains("Căn A-1201 – Nguyễn Văn An", noticeText);
        Assert.Contains($"Thời hạn: {VnDate(installment.GetProperty("dueDate").GetString())}", noticeText);   // date known ⇒ the date (ADR-089)
        Assert.Equal(before, await Statuses());

        // ------------------------------------------------------------------ ADR-096: sales staff generate payment notices only
        var noticeRole = await RoleAsync(t, "SALES_NOTICE", "prj.project.view", "sal.transaction.view", "col.schedule.view", "doc.document.view",
            "doc.paymentnotice.generate");
        var seller = await UserWithRoleAsync(t, "noticeseller", noticeRole);
        var sn = await TenantScenario.Ok(seller.Post("/api/v1/ctr/documents/generate", new { documentType = "PAYMENT_NOTICE",
            recordId = installment.GetProperty("id").GetInt64() }), Created);
        Assert.Equal("GENERATED", sn.Data.GetProperty("fileKind").GetString());
        Assert.Equal("FORBIDDEN", (await seller.Post("/api/v1/ctr/documents/generate", new { documentType = "DEPOSIT_AGREEMENT", recordId = tx })).ErrorCode);

        // ------------------------------------------------------------------ ADR-096: amount-in-words variants (tenant default; grammar fixed)
        var words = await TenantScenario.Ok(legal.Get("/api/v1/ctr/settings/number-words"), Ok);
        Assert.True(words.Data.GetProperty("isDefault").GetBoolean());
        Assert.Equal("Một triệu không trăm hai mươi tư nghìn một trăm linh năm đồng", words.Data.GetProperty("sample").GetString());
        Assert.Equal("FORBIDDEN", (await clerk.Put("/api/v1/ctr/settings/number-words", new { zero = "lẻ", thousand = "ngàn", fourAfterTens = "bốn" })).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await legal.Put("/api/v1/ctr/settings/number-words", new { zero = "le", thousand = "ngàn", fourAfterTens = "bốn" })).ErrorCode);
        var south = await TenantScenario.Ok(legal.Put("/api/v1/ctr/settings/number-words", new { zero = "lẻ", thousand = "ngàn", fourAfterTens = "bốn" }), Ok);
        Assert.Equal("Một triệu không trăm hai mươi bốn ngàn một trăm lẻ năm đồng", south.Data.GetProperty("sample").GetString());

        // ------------------------------------------------------------------ another tenant sees nothing
        var other = await TenantScenario.CreateAsync(db, Api);
        var strangerRole = await RoleAsync(other, "DOC_ALL", "prj.project.view", "sal.transaction.view", "col.schedule.view", "doc.document.view",
            "doc.document.generate", "ctr.template.view", "ctr.template.manage", "crm.customer.view");
        var stranger = await UserWithRoleAsync(other, "stranger", strangerRole);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.Get($"/api/v1/ctr/documents?documentType=DEPOSIT_AGREEMENT&recordId={tx}")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.Post("/api/v1/ctr/documents/generate",
            new { documentType = "DEPOSIT_AGREEMENT", recordId = tx, templateId = tpl.Id })).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.Get($"/api/v1/ctr/templates/{tpl.Id}")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.PostRaw($"/api/v1/ctr/templates/{tpl.Id}/preview", new { recordId = tx })).Status);
    }

    /// <summary>A minimal .docx: one paragraph per line; optionally the first field split over three runs, an installments table and further
    /// one-row tables (each the cells of a repeating row, block markers included).</summary>
    private static byte[] MergeDocx(IReadOnlyList<string> lines, bool splitFirst = false, bool installmentsTable = false,
        IReadOnlyList<string[]>? tables = null)
    {
        using var ms = new MemoryStream();
        using (var doc = WordprocessingDocument.Create(ms, DocumentFormat.OpenXml.WordprocessingDocumentType.Document))
        {
            var main = doc.AddMainDocumentPart();
            var bodyEl = new Body();
            for (var i = 0; i < lines.Count; i++)
            {
                var line = lines[i];
                var at = line.IndexOf("{{", StringComparison.Ordinal);
                if (splitFirst && i == 0 && at >= 0)
                {
                    // "{{leg" | "alEntity." | "name}}" in separate runs, as Word does after spell-check
                    var end = line.IndexOf("}}", at, StringComparison.Ordinal) + 2;
                    var token = line[at..end];
                    bodyEl.Append(new Paragraph(R(line[..at]), R(token[..5]), new Run(new RunProperties(new Bold()), new Text(token[5..14])),
                        R(token[14..]), R(line[end..])));
                }
                else bodyEl.Append(new Paragraph(R(line)));
            }
            if (installmentsTable)
                bodyEl.Append(new Table(
                    new TableRow(Cell("Đợt"), Cell("Tên đợt"), Cell("Số tiền")),
                    new TableRow(Cell("{{#installments}}{{seqNo}}"), Cell("{{name}}"), Cell("{{amountDue}}{{/installments}}"))));
            foreach (var cells in tables ?? [])
                bodyEl.Append(new Table(new TableRow(cells.Select(Cell))));
            main.Document = new Document(bodyEl);
            main.Document.Save();
        }
        return ms.ToArray();

        static Run R(string s) => new(new Text(s) { Space = DocumentFormat.OpenXml.SpaceProcessingModeValues.Preserve });
        static TableCell Cell(string s) => new(new Paragraph(R(s)));
    }

    /// <summary>The rows of every table of the document, cells joined by " | ".</summary>
    private static List<string> DocxTableRows(byte[] docx)
    {
        using var ms = new MemoryStream(docx);
        using var doc = WordprocessingDocument.Open(ms, false);
        return doc.MainDocumentPart!.Document.Body!.Descendants<TableRow>()
            .Select(r => string.Join(" | ", r.Elements<TableCell>().Select(c => string.Concat(c.Descendants<Text>().Select(x => x.Text))))).ToList();
    }

    private static string DocxText(byte[] docx)
    {
        using var ms = new MemoryStream(docx);
        using var doc = WordprocessingDocument.Open(ms, false);
        return string.Join("\n", doc.MainDocumentPart!.Document.Body!.Descendants<Paragraph>().Select(p => string.Concat(p.Descendants<Text>().Select(x => x.Text))));
    }
}
