using System.Globalization;
using System.Net;
using System.Text.Json;

namespace LandBase.IntegrationTests;

/// <summary>
/// ADR-085 on the records of the main chain: helpers that approve a merge template through DOC_TEMPLATE (uploaded by legal, approved by the head
/// of legal) and generate a document as a clerk who only views, then read the stored .docx back. Used by the contract chain (HĐMB), the handover
/// flow (thông báo / biên bản bàn giao) and the late-penalty test (thông báo phạt chậm thanh toán).
/// </summary>
public sealed partial class SalesTests
{
    private static readonly CultureInfo ViVn = CultureInfo.GetCultureInfo("vi-VN");
    private static string Vnd(decimal amount) => Math.Round(amount, 0, MidpointRounding.AwayFromZero).ToString("#,##0", ViVn);
    private static string VnDate(string? isoDate) => isoDate is null ? "" : DateOnly.Parse(isoDate, CultureInfo.InvariantCulture).ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

    /// <param name="Clerk">Generates documents: views every source record type, holds doc.document.generate, no personal-data permission.</param>
    private sealed record DocGenKit(TenantScenario T, ApiUser Legal, ApiUser LegalHead, ApiUser Clerk);

    /// <summary>The merged text and table rows of a generated document, as stored by the documents platform.</summary>
    private sealed record GeneratedDoc(long DocumentId, int VersionNo, string Text, List<string> Rows, string FileKind = "GENERATED", string FileName = "");

    private async Task<DocGenKit> DocGenKitAsync(TenantScenario t)
    {
        var legalRole = await RoleAsync(t, "DOCGEN_LEGAL", "prj.project.view", "doc.document.view", "doc.document.upload", "ctr.template.view",
            "ctr.template.manage", "doc.template.approve");
        var clerkRole = await RoleAsync(t, "DOCGEN_CLERK", "prj.project.view", "sal.transaction.view", "col.schedule.view", "col.penalty.view",
            "ctr.contract.view", "hdo.plan.view", "doc.document.view", "doc.document.generate");
        await TenantScenario.Ok(t.Admin.Post("/api/v1/wf/definitions", new { workflowCode = "DOCGEN", workflowName = "Duyệt mẫu tài liệu",
            documentType = "DOC_TEMPLATE", variant = "STANDARD", priority = 0,
            steps = new[] { new { stepNo = 1, stepName = "Pháp chế duyệt", approvalMode = "ANY", approverType = "ROLE", approverRoleId = legalRole } } }),
            Created);
        var legal = await UserWithRoleAsync(t, "docgenlegal", legalRole);
        var legalHead = await UserWithRoleAsync(t, "docgenhead", legalRole);
        var clerk = await UserWithRoleAsync(t, "docgenclerk", clerkRole);
        await legal.StepUp(TenantScenario.NewPassword);
        await legalHead.StepUp(TenantScenario.NewPassword);
        return new DocGenKit(t, legal, legalHead, clerk);
    }

    /// <summary>Uploads a merge template (one paragraph per line, one table per row template), submits and approves it.</summary>
    private async Task<long> ApprovedMergeTemplateAsync(DocGenKit k, string documentType, string code, string[] lines, string[][]? tables = null,
        string? contractKind = null, IReadOnlyDictionary<string, string>? extra = null)
    {
        var form = new Dictionary<string, string>
        {
            ["legalEntityId"] = k.T.LegalEntityId.ToString(), ["templateCode"] = code, ["templateName"] = "Mẫu " + code, ["documentType"] = documentType,
            ["effectiveFrom"] = Today,
        };
        if (contractKind is not null) form["contractKind"] = contractKind;
        foreach (var (key, value) in extra ?? new Dictionary<string, string>()) form[key] = value;
        var tpl = await TenantScenario.Ok(k.Legal.Upload("/api/v1/ctr/templates/merge", $"{code}.docx", MergeDocx(lines, tables: tables), form), Created);
        Assert.False(tpl.Data.GetProperty("containsPii").GetBoolean());
        await TenantScenario.Ok(k.Legal.Post($"/api/v1/ctr/templates/{tpl.Id}/submit", new { rowVersion = Rv(tpl) }), Ok);
        await TenantScenario.Ok(ActAsync(k.LegalHead, "DOC_TEMPLATE", tpl.Id, "APPROVE"), Ok);
        return tpl.Id;
    }

    /// <summary>Generates a document as the clerk and downloads the stored file through a signed link.</summary>
    private async Task<GeneratedDoc> GenerateDocAsync(DocGenKit k, string documentType, long recordId, long templateId)
    {
        var g = await TenantScenario.Ok(k.Clerk.Post("/api/v1/ctr/documents/generate", new { documentType, recordId }), Created);
        Assert.Equal(templateId, g.Data.GetProperty("templateId").GetInt64());
        var documentId = g.Data.GetProperty("documentId").GetInt64();
        var link = (await TenantScenario.Ok(k.Clerk.Get($"/api/v1/doc/documents/{documentId}/download-url"), Ok)).Data;
        var file = await new ApiUser(Api.CreateClient()).GetRaw(link.GetProperty("url").GetString()!);
        Assert.Equal(HttpStatusCode.OK, file.Status);
        var text = DocxText(file.Bytes);
        Assert.DoesNotContain("{{", text);
        return new GeneratedDoc(documentId, g.Data.GetProperty("documentVersionNo").GetInt32(), text, DocxTableRows(file.Bytes),
            g.Data.GetProperty("fileKind").GetString()!, g.Data.GetProperty("fileName").GetString()!);
    }

    // ------------------------------------------------------------------------------------------------ HĐMB from the signed contract of the chain

    /// <summary>
    /// SALE_CONTRACT from the signed contract: parties, property, price, the payment schedule of the contract version (one row per line, amount
    /// in words per row), the applied promotion, a contract custom field and the contract value in words. Nothing about the contract, the deal,
    /// the unit or the schedule changes.
    /// </summary>
    private async Task SaleContractDocumentAsync(DocGenKit k, ApiUser sales, ApiUser pm, long contractId, long transactionId, long propertyId,
        long customerId, JsonElement acceptedQuotation)
    {
        async Task<string> State()
        {
            var c = await TenantScenario.Ok(k.Clerk.Get($"/api/v1/ctr/contracts/{contractId}"), Ok);
            var d = await TenantScenario.Ok(sales.Get($"/api/v1/sal/transactions/{transactionId}"), Ok);
            var p = await TenantScenario.Ok(pm.Get($"/api/v1/prop/properties/{propertyId}"), Ok);
            var s = await TenantScenario.Ok(k.Clerk.Get($"/api/v1/col/schedules?transactionId={transactionId}"), Ok);
            return string.Join("/", Status(c), Rv(c), Status(d), Rv(d), p.Data.GetProperty("statuses").GetRawText(), s.Data.GetRawText());
        }
        var before = await State();
        var contract = (await TenantScenario.Ok(k.Clerk.Get($"/api/v1/ctr/contracts/{contractId}"), Ok)).Data;
        var buyerCode = (await TenantScenario.Ok(sales.Get($"/api/v1/crm/customers/{customerId}"), Ok)).Data.GetProperty("customerCode").GetString();

        var tpl = await ApprovedMergeTemplateAsync(k, "SALE_CONTRACT", "HDMB-TRON",
        [
            "HỢP ĐỒNG MUA BÁN CĂN HỘ số {{contract.number}}",
            "Bên bán: {{legalEntity.name}} – Dự án {{project.name}} ({{project.code}})",
            "Bên mua: {{buyer.fullName}} – mã khách {{buyer.code}} – {{buyer.type}}",
            "Căn hộ: {{property.code}}",
            "Mô tả căn: {{property.typeName}}, tầng {{property.floorNo}}, căn số {{property.unitNo}}, {{property.subdivisionName}} ({{property.subdivisionCode}}), thông thủy {{property.netAreaM2}} m²",
            "Giá niêm yết chưa VAT: {{price.listPriceExVat}} đồng; chiết khấu {{price.discountTotal}} đồng; giá bán chưa VAT {{price.netPriceExVat}} đồng",
            "Giá trị QSDĐ không chịu VAT: {{price.landValueDeductible}} đồng; thuế GTGT {{price.vatAmount}} đồng; KPBT {{price.maintenanceFee}} đồng",
            "Giá trị hợp đồng (gồm VAT): {{contract.valueIncVat}} đồng (Bằng chữ: {{contract.valueIncVat.words}})",
            "Ký ngày {{contract.signedDate}}, hiệu lực {{contract.effectiveDate}}",
            "Ngân hàng bảo lãnh: {{cf.NGAN_HANG_BL}}",
            "Phương thức thanh toán: {{paymentMethod.name}} – phạt chậm thanh toán {{paymentMethod.penaltyRate}}, ân hạn {{paymentMethod.penaltyGraceDays}} ngày, {{paymentMethod.penaltyCap}}",
        ],
        [
            ["{{#parties}}{{role}}", "{{code}}", "{{fullName}}", "{{ownershipPct}}{{/parties}}"],
            ["{{#promotions}}{{code}}", "{{name}}", "{{amount}}", "{{amount.words}}{{/promotions}}"],
            ["{{#installments}}Đợt {{seqNo}}", "{{name}}", "{{dueTerm}}", "{{amountDue}}", "{{amountDue.words}}{{/installments}}"],
        ], contractKind: "SALE_APARTMENT");
        var doc = await GenerateDocAsync(k, "SALE_CONTRACT", contractId, tpl);
        // ADR-096 (BQ-179): a generated sale contract is only a draft for review, never the signed original
        Assert.Equal("DRAFT_GENERATED", doc.FileKind);
        Assert.StartsWith("DU_THAO_SALE_CONTRACT_", doc.FileName);

        var lines = doc.Text.Split('\n');
        Assert.Contains($"HỢP ĐỒNG MUA BÁN CĂN HỘ số {contract.GetProperty("contractNo").GetString()}", lines);
        Assert.Contains("Bên bán: Công ty dự án 1 – Dự án Dự án bán hàng (SAL)", lines);
        Assert.Contains($"Bên mua: Nguyễn Văn An – mã khách {buyerCode} – Cá nhân", lines);
        Assert.Contains("Căn hộ: A-1201", lines);
        Assert.Contains("Mô tả căn: Căn hộ, tầng 12, căn số 01, Tháp 1 (T1), thông thủy 75,5 m²", lines);   // property facts (catalogue property.*)
        decimal Q(string name) => acceptedQuotation.GetProperty(name).GetDecimal();
        Assert.Contains($"Giá niêm yết chưa VAT: {Vnd(Q("priceExVat"))} đồng; chiết khấu {Vnd(Q("discountTotal"))} đồng; giá bán chưa VAT {Vnd(Q("netPriceExVat"))} đồng",
            lines);
        Assert.Contains($"Giá trị QSDĐ không chịu VAT: 500.000.000 đồng; thuế GTGT {Vnd(Q("vatAmount"))} đồng; KPBT {Vnd(Q("maintenanceFee"))} đồng", lines);
        Assert.Equal(4_102_500_000m, contract.GetProperty("contractValueIncVat").GetDecimal());   // 75,5 m² × 50 tr + 10 % VAT on (giá − QSDĐ)
        Assert.Contains("Giá trị hợp đồng (gồm VAT): 4.102.500.000 đồng (Bằng chữ: Bốn tỷ một trăm linh hai triệu năm trăm nghìn đồng)", lines);
        Assert.Contains($"Ký ngày {VnDate(Today)}, hiệu lực {VnDate(Today)}", lines);
        Assert.Contains("Ngân hàng bảo lãnh: Vietcombank", lines);
        Assert.Contains("Phương thức thanh toán: Tiêu chuẩn – phạt chậm thanh toán 0,02%/ngày trên số tiền chậm trả, ân hạn 5 ngày, "
                        + "Tối đa 8% giá trị hợp đồng", lines);   // ADR-089

        // blocks: the buyer as the only party, the applied gift, every line of the contract version's schedule (not the live collection schedule);
        // ADR-089: the due date when it is known, otherwise the due term in words of the payment method version the contract was made with
        Assert.Contains($"Bên mua | {buyerCode} | Nguyễn Văn An | 100%", doc.Rows);
        Assert.Contains("GIFT | Tặng nội thất | 50.000.000 | Năm mươi triệu đồng", doc.Rows);
        var schedule = contract.GetProperty("versions")[0].GetProperty("snapshot").GetProperty("schedule").EnumerateArray().ToList();
        var expectedRows = schedule.OrderBy(x => x.GetProperty("seqNo").GetInt32()).Select(x =>
        {
            var due = x.GetProperty("amountDue").GetDecimal();
            var dueDate = x.GetProperty("dueDate").ValueKind == JsonValueKind.String ? x.GetProperty("dueDate").GetString() : null;
            var dueTerm = dueDate is null ? x.GetProperty("dueTermText").GetString() : VnDate(dueDate);
            return $"Đợt {x.GetProperty("seqNo").GetInt32()} | {x.GetProperty("lineName").GetString()} | {dueTerm} | {Vnd(due)} | "
                   + (due == 0 ? "Không đồng" : "");
        }).ToList();
        var actualRows = doc.Rows.Where(r => r.StartsWith("Đợt ", StringComparison.Ordinal)).ToList();
        Assert.Equal(expectedRows.Count, actualRows.Count);
        for (var i = 0; i < expectedRows.Count; i++) Assert.StartsWith(expectedRows[i], actualRows[i]);
        Assert.Equal(4, actualRows.Count);
        Assert.StartsWith("Đợt 1 | Ký HĐMB | ", actualRows[0]);
        Assert.StartsWith($"Đợt 3 | Bàn giao | {OnHandoverTerm} | ", actualRows[2]);   // event-based rows print the term, not an empty date
        Assert.StartsWith($"Đợt 4 | Nhận sổ | {OnCertificateTerm} | ", actualRows[3]);
        var first = schedule.Single(x => x.GetProperty("seqNo").GetInt32() == 1).GetProperty("amountDue").GetDecimal();
        Assert.EndsWith($" | {Vnd(first)} | {WordsOf(first)}", actualRows[0]);

        Assert.Equal(before, await State());   // generating the contract changes nothing
    }

    // ------------------------------------------------------------------------------------------------ handover notice / minutes from the item

    private const string MinutesNoLine = "Số biên bản: {{handover.minutesNo}} – ngày bàn giao {{handover.handoverDate}}";

    /// <summary>Approves the handover notice and minutes templates; returns their ids.</summary>
    private async Task<(long Notice, long Minutes)> HandoverTemplatesAsync(DocGenKit k) =>
        (await ApprovedMergeTemplateAsync(k, "HANDOVER_NOTICE", "TBBG",
        [
            "THÔNG BÁO BÀN GIAO căn {{property.code}} – {{handover.planName}} ({{handover.planNo}}), lần {{handover.attemptNo}}",
            "Kính gửi: {{buyer.fullName}}",
            "Ngày dự kiến {{handover.plannedDate}}; lịch hẹn {{handover.appointmentTime}} ngày {{handover.appointmentDate}} tại {{handover.location}}",
            "Theo hợp đồng số {{contract.number}} ký ngày {{contract.signedDate}}",
        ], [["{{#installments}}{{seqNo}}", "{{name}}", "{{outstanding}}{{/installments}}"]]),
        await ApprovedMergeTemplateAsync(k, "HANDOVER_MINUTES", "BBBG", MinutesLines, extra: new Dictionary<string, string> { ["allowHandwriting"] = "true" }));

    /// <summary>ADR-096: the minutes template – the actual figures are required unless the template is made to be filled in by hand.</summary>
    private static readonly string[] MinutesLines =
        [
            "BIÊN BẢN BÀN GIAO căn {{property.code}} – {{handover.planNo}}",
            MinutesNoLine,
            "Diện tích bàn giao: {{handover.areaM2}} m²",
            "Chỉ số điện: {{handover.electricMeter}}; chỉ số nước: {{handover.waterMeter}}",
            "Số chìa khóa: {{handover.keysCount}}; số thẻ ra vào: {{handover.accessCardsCount}}",
            "Bên mua: {{buyer.fullName}}",
        ];

    /// <summary>The item, the unit and the deal as they stand (status and row version): generating must leave them as they are.</summary>
    private static async Task<string> HandoverStateAsync(ApiUser hm, ApiUser pm, long itemId, long propertyId)
    {
        var i = await TenantScenario.Ok(hm.Get($"/api/v1/hdo/items/{itemId}"), Ok);
        var p = await TenantScenario.Ok(pm.Get($"/api/v1/prop/properties/{propertyId}"), Ok);
        return string.Join("/", Status(i), Rv(i), i.Data.GetProperty("minutes").GetRawText(), p.Data.GetProperty("statuses").GetRawText());
    }

    /// <summary>HANDOVER_NOTICE for a scheduled item: plan, attempt, appointment in Vietnam time, contract, live schedule; nothing is "sent".</summary>
    private async Task HandoverNoticeDocumentAsync(DocGenKit k, long templateId, ApiUser hm, ApiUser pm, HandoverArrange a, long itemId,
        string planNo, DateTime appointmentAtUtc)
    {
        var before = await HandoverStateAsync(hm, pm, itemId, a.PropertyId);
        Assert.StartsWith("SCHEDULED/", before);
        var contract = (await TenantScenario.Ok(k.Clerk.Get($"/api/v1/ctr/contracts/{a.ContractId}"), Ok)).Data;
        var doc = await GenerateDocAsync(k, "HANDOVER_NOTICE", itemId, templateId);
        var lines = doc.Text.Split('\n');
        var vn = appointmentAtUtc.AddHours(7);
        Assert.Contains($"THÔNG BÁO BÀN GIAO căn A-1201 – Bàn giao tháp A đợt 1 ({planNo}), lần 1", lines);
        Assert.Contains("Kính gửi: Nguyễn Văn An", lines);
        Assert.Contains($"Ngày dự kiến {BusinessToday.AddDays(10):dd/MM/yyyy}; lịch hẹn {vn:HH:mm} ngày {vn:dd/MM/yyyy} tại Sảnh tháp A", lines);
        Assert.Contains($"Theo hợp đồng số {contract.GetProperty("contractNo").GetString()} ký ngày {VnDate(Today)}", lines);
        // the live collection schedule (the contract schedule that replaced the deposit one), cancelled lines left out
        var live = (await TenantScenario.Ok(k.Clerk.Get($"/api/v1/col/schedules?transactionId={a.TransactionId}"), Ok)).Data.EnumerateArray().First()
            .GetProperty("installments").EnumerateArray().Where(x => x.GetProperty("status").GetString() != "CANCELLED")
            .OrderBy(x => x.GetProperty("seqNo").GetInt32())
            .Select(x => $"{x.GetProperty("seqNo").GetInt32()} | {x.GetProperty("installmentName").GetString()} | {Vnd(x.GetProperty("outstanding").GetDecimal())}")
            .ToList();
        Assert.Equal(live, doc.Rows);
        Assert.Equal(before, await HandoverStateAsync(hm, pm, itemId, a.PropertyId));   // generating the notice is not "notified"
    }

    /// <summary>
    /// HANDOVER_MINUTES: without signed minutes the readings are blank (printed to fill in by hand, ADR-085); with signed minutes they come from
    /// them. Generating never signs or changes anything; a second generation is version 2 of the same document.
    /// </summary>
    private async Task<GeneratedDoc> HandoverMinutesDocumentAsync(DocGenKit k, long templateId, ApiUser hm, ApiUser pm, HandoverArrange a, long itemId,
        string planNo, JsonElement? signedMinutes)
    {
        var before = await HandoverStateAsync(hm, pm, itemId, a.PropertyId);
        if (signedMinutes is null)
        {
            // ADR-096 (BQ-179): a template not made for handwriting refuses to print minutes without the actual figures
            var strict = await ApprovedMergeTemplateAsync(k, "HANDOVER_MINUTES", "BBBG-STRICT", MinutesLines);
            var refused = await k.Clerk.Post("/api/v1/ctr/documents/generate", new { documentType = "HANDOVER_MINUTES", recordId = itemId, templateId = strict });
            Assert.Equal("DOCGEN_REQUIRED_DATA_MISSING", refused.ErrorCode);
            Assert.Equal(["handover.areaM2", "handover.electricMeter", "handover.handoverDate", "handover.waterMeter"],
                refused.Body.GetProperty("error").GetProperty("details").GetProperty("fields").EnumerateArray().Select(x => x.GetString()!).Order());
            var st = await TenantScenario.Ok(k.Legal.Get($"/api/v1/ctr/templates/{strict}"), Ok);
            await TenantScenario.Ok(k.Legal.Post($"/api/v1/ctr/templates/{strict}/retire", new { rowVersion = Rv(st), reason = "Mẫu thử ADR-096" }), Ok);
        }
        var doc = await GenerateDocAsync(k, "HANDOVER_MINUTES", itemId, templateId);
        var lines = doc.Text.Split('\n');
        Assert.Contains($"BIÊN BẢN BÀN GIAO căn A-1201 – {planNo}", lines);
        Assert.Contains("Bên mua: Nguyễn Văn An", lines);
        if (signedMinutes is not { } m)
        {
            Assert.Contains("Số biên bản:  – ngày bàn giao ……", lines);
            Assert.Contains("Diện tích bàn giao: …… m²", lines);
            Assert.Contains("Chỉ số điện: ……; chỉ số nước: ……", lines);
            Assert.Contains("Số chìa khóa: ; số thẻ ra vào: ", lines);
        }
        else
        {
            Assert.Contains($"Số biên bản: {m.GetProperty("minutesNo").GetString()} – ngày bàn giao {VnDate(Today)}", lines);
            Assert.Contains("Diện tích bàn giao: 72,5 m²", lines);
            Assert.Contains("Chỉ số điện: 12; chỉ số nước: 3", lines);
            Assert.Contains("Số chìa khóa: 2; số thẻ ra vào: 2", lines);
        }
        Assert.Equal(before, await HandoverStateAsync(hm, pm, itemId, a.PropertyId));   // generating the minutes is not signing them
        return doc;
    }

    // ------------------------------------------------------------------------------------------------ late-penalty notice (ADR-082)

    /// <summary>LATE_PENALTY_NOTICE from an issued notice: number, date, total in figures and words, one row per penalty line; nothing changes.</summary>
    private async Task<GeneratedDoc> LatePenaltyNoticeDocumentAsync(DocGenKit k, ApiUser officer, long noticeId, string noticeNo, decimal total)
    {
        async Task<string> State()
        {
            var list = await TenantScenario.Ok(officer.Get($"/api/v1/col/penalties/notices/{noticeId}"), Ok);
            return list.Data.GetRawText();
        }
        var before = await State();
        Assert.Contains("\"ISSUED\"", before);
        var tpl = await ApprovedMergeTemplateAsync(k, "LATE_PENALTY_NOTICE", "TBPCT",
        [
            "THÔNG BÁO PHẠT CHẬM THANH TOÁN số {{penalty.noticeNo}} – căn {{property.code}}",
            "Kính gửi: {{buyer.fullName}}",
            "Tiền phạt tính đến ngày {{penalty.periodTo}}: {{penalty.totalAmount}} đồng (Bằng chữ: {{penalty.totalAmount.words}})",
        ], [["{{#penaltyLines}}{{seqNo}}", "{{installmentName}}", "{{periodFrom}}", "{{periodTo}}", "{{days}}", "{{overdueAmount}}",
            "{{amount}}{{/penaltyLines}}"]]);
        var doc = await GenerateDocAsync(k, "LATE_PENALTY_NOTICE", noticeId, tpl);
        var lines = doc.Text.Split('\n');
        Assert.Contains($"THÔNG BÁO PHẠT CHẬM THANH TOÁN số {noticeNo} – căn A-1201", lines);
        Assert.Contains("Kính gửi: Nguyễn Văn An", lines);
        Assert.Contains($"Tiền phạt tính đến ngày {BusinessToday:dd/MM/yyyy}: {Vnd(total)} đồng (Bằng chữ: Bốn triệu bốn trăm năm mươi nghìn đồng)", lines);
        Assert.Equal(4_450_000m, total);
        var noticeLines = JsonDocument.Parse(before).RootElement.GetProperty("lines").EnumerateArray().Select(l =>
            $"{l.GetProperty("seqNo").GetInt32()} | {l.GetProperty("installmentName").GetString()} | {VnDate(l.GetProperty("periodFrom").GetString())} | "
            + $"{VnDate(l.GetProperty("periodTo").GetString())} | {l.GetProperty("accrualDays").GetInt32()} | {Vnd(l.GetProperty("overdueAtPeriodEnd").GetDecimal())} | "
            + Vnd(l.GetProperty("amount").GetDecimal())).ToList();
        Assert.Equal(noticeLines, doc.Rows);
        Assert.EndsWith(" | 40 | 200.000.000 | 4.450.000", Assert.Single(doc.Rows));   // 40 days late; 200 tr still overdue at the end
        Assert.Equal(before, await State());   // generating the notice changes neither its status nor its amounts
        return doc;
    }

    /// <summary>The expected "bằng chữ" for the amounts this chain prints (independent of the generator's code).</summary>
    private static string WordsOf(decimal amount) => amount switch
    {
        930_750_000m => "Chín trăm ba mươi triệu bảy trăm năm mươi nghìn đồng",   // 30 % × 3.775 tr + VAT − 300 tr cọc
        _ => throw new InvalidOperationException($"no expected words for {amount}"),
    };
}
