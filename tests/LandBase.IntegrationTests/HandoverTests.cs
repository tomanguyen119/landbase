using System.Text.Json;
using Dapper;
using Microsoft.Data.SqlClient;
using LandBase.Platform.Abstractions;

namespace LandBase.IntegrationTests;

/// <summary>
/// Sprint 15 end-to-end (M21 slice 1, ADR-022), continuing the signed contract of the Sprint 13 scenario: a handover plan approved through
/// workflow HANDOVER_PLAN; the unit added; eligibility checked four-eyes – INCOMPLETE without HDO_FINANCIAL_CONDITIONS (no 100 % default),
/// FAIL with the shortfall of the due installment under the approved rule, stale when the money moves before confirmation, PASS once paid;
/// invitation, appointment, notice and inspection never hand the unit over, nor do signed minutes; completion by someone other than the
/// recorder re-checks on the handover date (refused while money is missing) and moves the unit, the deal and the ON_HANDOVER installment.
/// Sprint 16 (ADR-023) inside the same visit: a checklist inspection with the customer raises a blocking defect (no minutes until it is fixed,
/// verified by someone other than the fixer, closed) and a cosmetic one that the customer accepts in the minutes – the unit is HANDED_OVER_WITH_DEFECTS
/// until that defect is closed too; a defect recorded after the minutes requires new minutes.
/// </summary>
public sealed partial class SalesTests
{
    private sealed record HandoverArrange(TenantScenario T, long TenantId, ApiUser Pm, ApiUser Director, ApiUser Maker, ApiUser Approver, ApiUser Cashier,
        ApiUser Accountant, ApiUser Collector, ApiUser Controller, ApiUser SigAdmin1, ApiUser SigAdmin2, long PropertyId, long TransactionId, long ContractId,
        long DueInstallmentId, decimal DueAmount, long Receipt1, long Receipt2, DocGenKit? Docs = null);

    private async Task HandoverFlowAsync(HandoverArrange a)
    {
        var t = a.T;
        var tx = a.TransactionId;
        var managerRole = await RoleAsync(t, "HANDOVER_TEAM", "prj.project.view", "sal.transaction.view", "doc.document.view", "doc.document.upload",
            "hdo.plan.view", "hdo.plan.manage", "hdo.eligibility.prepare", "hdo.appointment.manage", "hdo.inspection.perform", "hdo.minutes.sign",
            "hdo.defect.view", "hdo.defect.manage", "hdo.config.manage");
        var headRole = await RoleAsync(t, "HANDOVER_HEAD", "prj.project.view", "doc.document.view", "doc.document.upload", "hdo.plan.view",
            "hdo.plan.approve", "hdo.eligibility.prepare", "hdo.eligibility.confirm", "hdo.minutes.sign", "hdo.handover.complete", "hdo.defect.view",
            "hdo.defect.manage", "hdo.defect.verify");
        var techRole = await RoleAsync(t, "HANDOVER_TECH", "prj.project.view", "doc.document.view", "doc.document.upload", "hdo.defect.view",
            "hdo.defect.manage", "hdo.defect.verify");
        await TenantScenario.Ok(t.Admin.Post("/api/v1/wf/definitions", new { workflowCode = "HDOPLAN", workflowName = "HDOPLAN", documentType = "HANDOVER_PLAN",
            variant = "STANDARD", priority = 0,
            steps = new[] { new { stepNo = 1, stepName = "Duyệt", approvalMode = "ANY", approverType = "ROLE", approverRoleId = headRole } } }), Created);
        var hm = await UserWithRoleAsync(t, "hdoteam", managerRole);
        var head = await UserWithRoleAsync(t, "hdohead", headRole);
        var tech = await UserWithRoleAsync(t, "hdotech", techRole);
        async Task<long> UserId(ApiUser u) => (await u.Get("/api/v1/auth/me")).Data.GetProperty("userId").GetInt64();
        async Task<long> Upload(ApiUser u, string title, string category) =>
            (await TenantScenario.Ok(u.Upload("/api/v1/doc/documents", $"{title}.pdf", DocumentTests.Pdf(title),
                new Dictionary<string, string> { ["title"] = title, ["category"] = category, ["confidentiality"] = "INTERNAL" }), Created)).Id;
        async Task<JsonElement> Unit() => (await TenantScenario.Ok(a.Pm.Get($"/api/v1/prop/properties/{a.PropertyId}"), Ok)).Data.GetProperty("statuses");
        string Of(JsonElement e, string name) => e.GetProperty(name).GetString()!;

        // ------------------------------------------------------------------ plan: drafted by the team, approved by the head (not the author)
        var project = (await TenantScenario.Ok(a.Pm.Get($"/api/v1/prop/properties/{a.PropertyId}"), Ok)).Data.GetProperty("projectId").GetInt64();
        var plan = await TenantScenario.Ok(hm.Post("/api/v1/hdo/plans", new { projectId = project, planName = "Bàn giao tháp A đợt 1", plannedStart = Today,
            plannedEnd = BusinessToday.AddDays(60).ToString("yyyy-MM-dd"), ownerUserId = await UserId(hm) }), Created);
        Assert.Equal("DRAFT", Status(plan));
        Assert.StartsWith("KHBG", plan.Data.GetProperty("planNo").GetString());
        Assert.Equal("HDO_PLAN_NOT_APPROVED", (await hm.Post($"/api/v1/hdo/plans/{plan.Id}/items", new { transactionId = tx })).ErrorCode);
        await TenantScenario.Ok(hm.Post($"/api/v1/hdo/plans/{plan.Id}/submit", new { rowVersion = Rv(plan) }), Ok);
        await head.StepUp(TenantScenario.NewPassword);
        await TenantScenario.Ok(ActAsync(head, "HANDOVER_PLAN", plan.Id, "APPROVE", "Đồng ý kế hoạch"), Ok);
        Assert.Equal("APPROVED", Status(await TenantScenario.Ok(hm.Get($"/api/v1/hdo/plans/{plan.Id}"), Ok)));

        // ------------------------------------------------------------------ the unit joins the plan; one active attempt per unit
        var added = await TenantScenario.Ok(hm.Post($"/api/v1/hdo/plans/{plan.Id}/items", new { transactionId = tx,
            plannedDate = BusinessToday.AddDays(10).ToString("yyyy-MM-dd") }), Created);
        var itemId = added.Id;
        Assert.Equal(("PENDING_ELIGIBILITY", a.ContractId, 1), (Status(added), added.Data.GetProperty("contractId").GetInt64(),
            added.Data.GetProperty("attemptNo").GetInt32()));
        Assert.Equal("PENDING_ELIGIBILITY", Of(await Unit(), "handover"));
        Assert.Equal("IN_PROGRESS", Status(await TenantScenario.Ok(hm.Get($"/api/v1/hdo/plans/{plan.Id}"), Ok)));
        Assert.Equal("HDO_ITEM_EXISTS", (await hm.Post($"/api/v1/hdo/plans/{plan.Id}/items", new { transactionId = tx })).ErrorCode);
        Dictionary<string, string> Results(ApiUser.Result r) => r.Data.GetProperty("latestCheck").GetProperty("results").EnumerateArray()
            .ToDictionary(x => x.GetProperty("requirementCode").GetString()!, x => x.GetProperty("result").GetString()!);
        long CheckId(ApiUser.Result r) => r.Data.GetProperty("latestEligibilityCheckId").GetInt64();

        // construction accepted on site (the construction module is a later slice – set directly as the gate is in other tests)
        await db.AsTenantAdminAsync(a.TenantId, [t.LegalEntityId], c => c.ExecuteAsync(
            "UPDATE prop.Property SET ConstructionStatus = 'TECHNICALLY_ACCEPTED' WHERE Id = @PropertyId", new { a.PropertyId }));
        var qcDoc = await Upload(hm, "Bien ban QC noi bo A-1201", "HANDOVER");
        object[] manual =
        [
            new { requirementCode = "CUSTOMER_INFO", result = "PASS", note = "Đối chiếu CCCD bản gốc của khách" },
            new { requirementCode = "TECH_INTERNAL_QC", result = "PASS", evidenceDocumentId = qcDoc },
            new { requirementCode = "DOC_HANDOVER_PACKAGE", result = "PASS", note = "Đủ hướng dẫn sử dụng, 2 bộ chìa khóa" },
        ];
        Assert.Equal("VALIDATION_ERROR", (await hm.Post($"/api/v1/hdo/items/{itemId}/eligibility-checks", new { manual = new[]
            { new { requirementCode = "CUSTOMER_INFO", result = "FAIL" } } })).ErrorCode);   // a FAIL needs a note

        // ------------------------------------------------------------------ no approved financial rule ⇒ INCOMPLETE, never "paid 100 %" by default
        var noRule = await TenantScenario.Ok(hm.Post($"/api/v1/hdo/items/{itemId}/eligibility-checks", new { manual }), Ok);
        var check = noRule.Data.GetProperty("latestCheck");
        Assert.Equal(("INCOMPLETE", "DRAFT"), (check.GetProperty("outcome").GetString(), check.GetProperty("status").GetString()));
        var r0 = Results(noRule);
        Assert.Equal(9, r0.Count);
        Assert.Equal(("NOT_CHECKED", "NOT_CHECKED"), (r0["FIN_DUE_PAID"], r0["FIN_REQUIRED_ITEMS"]));
        Assert.All(new[] { "CTR_VALID", "DEAL_ACTIVE", "TECH_CONSTRUCTION_DONE", "TECH_NO_BLOCKING_DEFECT", "CUSTOMER_INFO", "TECH_INTERNAL_QC", "DOC_HANDOVER_PACKAGE" },
            k => Assert.Equal("PASS", r0[k]));
        Assert.Equal("FORBIDDEN", (await hm.Post($"/api/v1/hdo/eligibility-checks/{CheckId(noRule)}/confirm")).ErrorCode);
        var incomplete = await TenantScenario.Ok(head.Post($"/api/v1/hdo/eligibility-checks/{CheckId(noRule)}/confirm"), Ok);
        Assert.Equal("NOT_ELIGIBLE", Status(incomplete));
        Assert.Equal("PENDING_ELIGIBILITY", Of(await Unit(), "handover"));

        // ------------------------------------------------------------------ the approved rule: due installments paid on the check date, nothing more
        await ApproveRuleAsync(a.Maker, a.Approver, t, "HDO_FINANCIAL_CONDITIONS", new { basis = "CONTRACT_SCHEDULE", requireDueInstallmentsPaid = true,
            asOf = "CHECK_DATE", requiredComponents = Array.Empty<string>(), requiredTriggerTypes = Array.Empty<string>(), toleranceAmount = 0 });
        var short1 = await TenantScenario.Ok(hm.Post($"/api/v1/hdo/items/{itemId}/eligibility-checks", new { manual }), Ok);
        check = short1.Data.GetProperty("latestCheck");
        Assert.Equal(("FAIL", a.DueAmount), (check.GetProperty("outcome").GetString(), check.GetProperty("shortfallAmount").GetDecimal()));
        Assert.Equal(("FAIL", "NOT_APPLICABLE"), (Results(short1)["FIN_DUE_PAID"], Results(short1)["FIN_REQUIRED_ITEMS"]));
        var evidence = JsonDocument.Parse(check.GetProperty("results").EnumerateArray()
            .Single(x => x.GetProperty("requirementCode").GetString() == "FIN_DUE_PAID").GetProperty("evidenceJson").GetString()!).RootElement;
        Assert.Equal([a.DueInstallmentId], evidence.GetProperty("lines").EnumerateArray()
            .Where(x => x.GetProperty("outstanding").GetDecimal() > 0).Select(x => x.GetProperty("installmentId").GetInt64()).ToList());
        Assert.Equal(2, short1.Data.GetProperty("checks").GetArrayLength());

        // the money comes in: a receipt allocated by the rule, the two waiting receipts by hand
        var r3 = await TenantScenario.Ok(a.Cashier.Post("/api/v1/pay/receipts", new { transactionId = tx, receiptChannel = "BANK_TRANSFER",
            receivedDate = Today, amount = a.DueAmount - 150_000_000m, bankReference = "FT26HDO1" }), Created);
        var c3 = await TenantScenario.Ok(a.Accountant.Post($"/api/v1/pay/receipts/{r3.Id}/confirm"), Ok);
        var r3Rule = c3.Data.GetProperty("allocations").EnumerateArray().Single().GetProperty("id").GetInt64();
        foreach (var (rid, amount) in new[] { (a.Receipt1, 100_000_000m), (a.Receipt2, 50_000_000m) })
            await TenantScenario.Ok(a.Collector.Post($"/api/v1/pay/receipts/{rid}/allocations",
                new { lines = new[] { new { installmentId = a.DueInstallmentId, amount } }, note = "Khớp tiền khách nộp cho đợt ký HĐ" }), Ok);

        // ------------------------------------------------------------------ four eyes: the preparer never confirms; facts that moved make the check stale
        var own = await TenantScenario.Ok(head.Post($"/api/v1/hdo/items/{itemId}/eligibility-checks", new { manual }), Ok);
        Assert.Equal("PASS", own.Data.GetProperty("latestCheck").GetProperty("outcome").GetString());
        Assert.Equal("SOD_VIOLATION", (await head.Post($"/api/v1/hdo/eligibility-checks/{CheckId(own)}/confirm")).ErrorCode);
        var ready = await TenantScenario.Ok(hm.Post($"/api/v1/hdo/items/{itemId}/eligibility-checks", new { manual }), Ok);
        Assert.Equal(("PASS", 0m), (ready.Data.GetProperty("latestCheck").GetProperty("outcome").GetString(),
            ready.Data.GetProperty("latestCheck").GetProperty("shortfallAmount").GetDecimal()));
        Assert.Equal("SUPERSEDED", ready.Data.GetProperty("checks").EnumerateArray().Single(x => x.GetProperty("id").GetInt64() == CheckId(own))
            .GetProperty("status").GetString());
        await TenantScenario.Ok(a.Controller.Post($"/api/v1/pay/allocations/{r3Rule}/reverse", new { reason = "Đối chiếu lại sao kê" }), Ok);
        Assert.Equal("HDO_CHECK_STALE", (await head.Post($"/api/v1/hdo/eligibility-checks/{CheckId(ready)}/confirm")).ErrorCode);
        var r3Manual = (await TenantScenario.Ok(a.Collector.Post($"/api/v1/pay/receipts/{r3.Id}/allocations",
            new { lines = new[] { new { installmentId = a.DueInstallmentId, amount = a.DueAmount - 150_000_000m } }, note = "Khớp lại sau đối chiếu" }), Ok))
            .Data.GetProperty("allocations").EnumerateArray().Last(x => x.GetProperty("method").GetString() == "MANUAL").GetProperty("id").GetInt64();
        ready = await TenantScenario.Ok(hm.Post($"/api/v1/hdo/items/{itemId}/eligibility-checks", new { manual }), Ok);
        Assert.Equal("PASS", ready.Data.GetProperty("latestCheck").GetProperty("outcome").GetString());
        var eligible = await TenantScenario.Ok(head.Post($"/api/v1/hdo/eligibility-checks/{CheckId(ready)}/confirm"), Ok);
        Assert.Equal("ELIGIBLE", Status(eligible));
        var unit = await Unit();
        Assert.Equal(("ELIGIBLE", "HANDOVER_READY"), (Of(unit, "handover"), Of(unit, "construction")));

        // ------------------------------------------------------------------ invitation, appointment, notice, inspection: none of them hands over
        var invited = await TenantScenario.Ok(hm.Post($"/api/v1/hdo/items/{itemId}/invite", new { rowVersion = Rv(eligible) }), Ok);
        Assert.Equal("AWAITING_REGISTRATION", Status(invited));
        Assert.Equal("VALIDATION_ERROR", (await hm.Post($"/api/v1/hdo/items/{itemId}/schedule", new { rowVersion = Rv(invited),
            appointmentAt = DateTime.UtcNow.AddDays(-2), location = "Sảnh tháp A" })).ErrorCode);
        var appointmentAt = DateTime.UtcNow.AddDays(1);
        appointmentAt = new DateTime(appointmentAt.Ticks - appointmentAt.Ticks % TimeSpan.TicksPerMinute, DateTimeKind.Utc);
        var scheduled = await TenantScenario.Ok(hm.Post($"/api/v1/hdo/items/{itemId}/schedule", new { rowVersion = Rv(invited),
            appointmentAt, location = "Sảnh tháp A" }), Ok);
        Assert.Equal("SCHEDULED", Status(scheduled));
        // the handover notice generated from the item (ADR-085, DocumentGenerationChainTests.cs): not recorded as sent
        var planNo = plan.Data.GetProperty("planNo").GetString()!;
        var hdoTemplates = a.Docs is { } kit ? await HandoverTemplatesAsync(kit) : default;
        if (a.Docs is { } d1) await HandoverNoticeDocumentAsync(d1, hdoTemplates.Notice, hm, a.Pm, a, itemId, planNo, appointmentAt);
        Assert.Equal("INVALID_TRANSITION", (await hm.Post($"/api/v1/hdo/items/{itemId}/start-inspection", new { rowVersion = Rv(scheduled) })).ErrorCode);
        var notice = await Upload(hm, "Thong bao ban giao A-1201", "HANDOVER");
        var notified = await TenantScenario.Ok(hm.Post($"/api/v1/hdo/items/{itemId}/notify", new { rowVersion = Rv(scheduled), channel = "EMAIL",
            sentAt = DateTime.UtcNow, noticeDocumentId = notice }), Ok);
        Assert.Equal(("NOTIFIED", true), (Status(notified), notified.Data.GetProperty("isActive").GetBoolean()));
        Assert.Equal("NOTIFIED", Of(await Unit(), "handover"));
        var inspecting = await TenantScenario.Ok(hm.Post($"/api/v1/hdo/items/{itemId}/start-inspection", new { rowVersion = Rv(notified) }), Ok);

        // ------------------------------------------------------------------ checklist inspection with the customer (ADR-023)
        await TenantScenario.Ok(hm.Post("/api/v1/hdo/defect-categories", new { categoryCode = "DIEN", categoryName = "Hệ thống điện", defaultSeverity = "MAJOR",
            slaDays = 7 }), Created);
        await TenantScenario.Ok(hm.Post("/api/v1/hdo/defect-categories", new { categoryCode = "HOAN_THIEN", categoryName = "Hoàn thiện" }), Created);
        Assert.Equal("HDO_CATEGORY_EXISTS", (await hm.Post("/api/v1/hdo/defect-categories", new { categoryCode = "DIEN", categoryName = "x" })).ErrorCode);
        var tpl = await TenantScenario.Ok(hm.Post("/api/v1/hdo/checklist-templates", new { templateCode = "KT_CANHO", templateName = "Kiểm tra căn hộ",
            purpose = "SITE_INSPECTION", items = new object[]
            {
                new { areaCode = "PHONG_KHACH", itemCode = "CUA_BAN_CONG", itemName = "Cửa ban công", resultType = "PASS_FAIL", photoRequired = "ON_FAIL",
                    defaultCategoryCode = "HOAN_THIEN" },
                new { areaCode = "DIEN", itemCode = "DIEN_AP", itemName = "Điện áp ổ cắm", resultType = "NUMBER", unit = "V", minValue = 210, maxValue = 240,
                    photoRequired = "NEVER", defaultCategoryCode = "DIEN" },
                new { areaCode = "KHAC", itemCode = "GHI_CHU", itemName = "Ghi chú khác", resultType = "TEXT", photoRequired = "NEVER", isMandatory = false },
            } }), Created);
        Assert.Equal(("DRAFT", 1), (Status(tpl), tpl.Data.GetProperty("versionNo").GetInt32()));
        Assert.Equal("VALIDATION_ERROR", (await hm.Post($"/api/v1/hdo/items/{itemId}/inspections", new { templateId = tpl.Id,
            inspectionKind = "WITH_CUSTOMER" })).ErrorCode);   // a draft template is not used
        var active = await TenantScenario.Ok(hm.Post($"/api/v1/hdo/checklist-templates/{tpl.Id}/activate", new { rowVersion = Rv(tpl) }), Ok);
        Assert.Equal("ACTIVE", Status(active));
        Assert.Equal("HDO_TEMPLATE_NOT_DRAFT", (await hm.Put($"/api/v1/hdo/checklist-templates/{tpl.Id}", new { rowVersion = Rv(active),
            templateName = "Sửa", items = Array.Empty<object>() })).ErrorCode);
        long ItemOf(string code) => active.Data.GetProperty("items").EnumerateArray().Single(x => x.GetProperty("itemCode").GetString() == code)
            .GetProperty("id").GetInt64();
        Assert.Equal("INVALID_TRANSITION", (await hm.Post($"/api/v1/hdo/items/{itemId}/inspections", new { templateId = tpl.Id,
            inspectionKind = "INTERNAL_PRE_HANDOVER" })).ErrorCode);   // the internal check is before the visit
        var insp = await TenantScenario.Ok(hm.Post($"/api/v1/hdo/items/{itemId}/inspections", new { templateId = tpl.Id, inspectionKind = "WITH_CUSTOMER" }),
            Created);
        Assert.StartsWith("KTHT", insp.Data.GetProperty("inspectionNo").GetString());
        Assert.Equal("HDO_INSPECTION_OPEN", (await hm.Post($"/api/v1/hdo/items/{itemId}/finish-inspection", new { rowVersion = Rv(inspecting) })).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await hm.Put($"/api/v1/hdo/inspections/{insp.Id}/results", new { rowVersion = Rv(insp),
            results = new[] { new { templateItemId = ItemOf("DIEN_AP"), result = "PASS", numericValue = 180m } } })).ErrorCode);   // out of range is a FAIL
        Assert.Equal("VALIDATION_ERROR", (await hm.Put($"/api/v1/hdo/inspections/{insp.Id}/results", new { rowVersion = Rv(insp),
            results = new[] { new { templateItemId = ItemOf("CUA_BAN_CONG"), result = "FAIL", note = "Trầy" } } })).ErrorCode);   // photo required on FAIL
        var doorPhoto = await Upload(hm, "Anh cua ban cong", "HANDOVER");
        var withResults = await TenantScenario.Ok(hm.Put($"/api/v1/hdo/inspections/{insp.Id}/results", new { rowVersion = Rv(insp), results = new object[]
        {
            new { templateItemId = ItemOf("CUA_BAN_CONG"), result = "FAIL", photoDocumentIds = new[] { doorPhoto },
                defect = new { description = "Trầy nhẹ cánh cửa ban công", blocksHandover = false } },
            new { templateItemId = ItemOf("DIEN_AP"), result = "FAIL", numericValue = 180m,
                defect = new { severity = "CRITICAL", description = "Điện áp ổ cắm phòng ngủ thấp", blocksHandover = true } },
        } }), Ok);
        var results = withResults.Data.GetProperty("results").EnumerateArray().ToDictionary(x => x.GetProperty("itemCode").GetString()!);
        var cosmetic = results["CUA_BAN_CONG"].GetProperty("defectId").GetInt64();
        var blocking = results["DIEN_AP"].GetProperty("defectId").GetInt64();
        Assert.Equal("HDO_RESULT_HAS_DEFECT", (await hm.Put($"/api/v1/hdo/inspections/{insp.Id}/results", new { rowVersion = Rv(withResults),
            results = new[] { new { templateItemId = ItemOf("DIEN_AP"), result = "PASS", numericValue = 220m } } })).ErrorCode);
        var inspected = await TenantScenario.Ok(hm.Post($"/api/v1/hdo/inspections/{insp.Id}/complete", new { rowVersion = Rv(withResults) }), Ok);
        Assert.Equal(("COMPLETED", "FAIL"), (Status(inspected), inspected.Data.GetProperty("outcome").GetString()));   // GHI_CHU is optional
        var bd = await TenantScenario.Ok(hm.Get($"/api/v1/hdo/defects/{blocking}"), Ok);
        Assert.Equal(("NEW", "DIEN", true, BusinessToday.AddDays(7).ToString("yyyy-MM-dd")), (Status(bd), bd.Data.GetProperty("categoryCode").GetString(),
            bd.Data.GetProperty("blocksHandover").GetBoolean(), bd.Data.GetProperty("dueDate").GetString()));
        Assert.Equal(("HANDOVER_INSPECTION", "HOAN_THIEN"), ((await TenantScenario.Ok(hm.Get($"/api/v1/hdo/defects/{cosmetic}"), Ok)).Data.GetProperty("source")
            .GetString(), (await TenantScenario.Ok(hm.Get($"/api/v1/hdo/defects/{cosmetic}"), Ok)).Data.GetProperty("categoryCode").GetString()));
        Assert.Equal(2, (await TenantScenario.Ok(a.Pm.Get($"/api/v1/prop/properties/{a.PropertyId}"), Ok)).Data.GetProperty("openDefectCount").GetInt32());

        // a blocking defect: no minutes – fixed by the technician (photo "after"), verified by someone else, closed on the customer's word
        var current = await TenantScenario.Ok(hm.Get($"/api/v1/hdo/items/{itemId}"), Ok);
        Assert.Equal("HDO_BLOCKING_DEFECTS", (await hm.Post($"/api/v1/hdo/items/{itemId}/finish-inspection", new { rowVersion = Rv(current) })).ErrorCode);
        var techId = await UserId(tech);
        async Task<ApiUser.Result> Step(ApiUser u, long defect, string action, object extra)
        {
            var d = await TenantScenario.Ok(u.Get($"/api/v1/hdo/defects/{defect}"), Ok);
            var body = JsonSerializer.SerializeToElement(extra).EnumerateObject().ToDictionary(x => x.Name, x => (object?)x.Value);
            body["rowVersion"] = Rv(d);
            return await u.Post($"/api/v1/hdo/defects/{defect}/{action}", body);
        }
        await TenantScenario.Ok(Step(hm, blocking, "assign", new { responsibleUserId = await UserId(head) }), Ok);
        await TenantScenario.Ok(Step(head, blocking, "start", new { }), Ok);
        Assert.Equal("VALIDATION_ERROR", (await Step(head, blocking, "fix", new { note = "Đã thay dây" })).ErrorCode);   // photos "after" required
        var after = await Upload(head, "Anh sau sua dien", "HANDOVER");
        await TenantScenario.Ok(Step(head, blocking, "fix", new { note = "Thay aptomat, đo lại 225V", photoDocumentIds = new[] { after } }), Ok);
        Assert.Equal("SOD_VIOLATION", (await Step(head, blocking, "verify", new { pass = true })).ErrorCode);   // the fixer never verifies
        Assert.Equal("FORBIDDEN", (await Step(hm, blocking, "verify", new { pass = true })).ErrorCode);
        Assert.Equal("FAILED_VERIFICATION", Status(await TenantScenario.Ok(Step(tech, blocking, "verify", new { pass = false, note = "Còn sụt áp" }), Ok)));
        await TenantScenario.Ok(Step(head, blocking, "start", new { }), Ok);
        await TenantScenario.Ok(Step(head, blocking, "fix", new { note = "Đi lại dây", photoDocumentIds = new[] { after } }), Ok);
        Assert.Equal("DONE", Status(await TenantScenario.Ok(Step(tech, blocking, "verify", new { pass = true }), Ok)));
        var closedBlocking = await TenantScenario.Ok(Step(tech, blocking, "close", new { note = "Khách đo lại và xác nhận" }), Ok);
        Assert.Equal("CLOSED", Status(closedBlocking));
        Assert.Equal(["CREATE", "ASSIGN", "START", "FIX", "VERIFY_FAIL", "START", "FIX", "VERIFY_PASS", "CLOSE"], closedBlocking.Data.GetProperty("actions")
            .EnumerateArray().Select(x => x.GetProperty("actionType").GetString()).ToList());
        Assert.Equal(1, (await TenantScenario.Ok(a.Pm.Get($"/api/v1/prop/properties/{a.PropertyId}"), Ok)).Data.GetProperty("openDefectCount").GetInt32());
        current = await TenantScenario.Ok(hm.Get($"/api/v1/hdo/items/{itemId}"), Ok);
        var drafting = await TenantScenario.Ok(hm.Post($"/api/v1/hdo/items/{itemId}/finish-inspection", new { rowVersion = Rv(current),
            note = "Trầy nhẹ cửa ban công – khách đồng ý nhận, CĐT khắc phục sau" }), Ok);
        Assert.Equal("MINUTES_DRAFTING", Status(drafting));
        // the minutes generated before any are signed: the readings are blank, to be filled in by hand (ADR-085)
        GeneratedDoc? blankMinutes = a.Docs is { } d2 ? await HandoverMinutesDocumentAsync(d2, hdoTemplates.Minutes, hm, a.Pm, a, itemId, planNo, null) : null;
        Assert.Equal("STEP_UP_REQUIRED", (await hm.Post($"/api/v1/hdo/items/{itemId}/minutes", new { rowVersion = Rv(drafting) })).ErrorCode);
        Assert.Equal("HDO_MINUTES_REQUIRED", (await head.Post($"/api/v1/hdo/items/{itemId}/complete", new { rowVersion = Rv(drafting) })).ErrorCode);

        // ------------------------------------------------------------------ signed minutes: the developer's signer needs a HANDOVER_MINUTES authority
        await hm.StepUp(TenantScenario.NewPassword);
        var scan = await Upload(hm, "Bien ban ban giao A-1201 da ky", "HANDOVER");
        var director = await UserId(a.Director);
        object Minutes(ApiUser.Result r) => new { rowVersion = Rv(r), handoverDate = Today, handoverAreaM2 = 72.5m, electricMeterReading = 12m,
            waterMeterReading = 3m, keysCount = 2, accessCardsCount = 2, customerOpinion = "Đồng ý nhận nhà", developerSignerUserId = director, signedDocumentId = scan,
            remediationCommitment = "Thay cánh cửa ban công trong 15 ngày" };
        Assert.Equal("HDO_SIGNER_NOT_AUTHORIZED", (await hm.Post($"/api/v1/hdo/items/{itemId}/minutes", Minutes(drafting))).ErrorCode);
        var authDoc = await Upload(a.SigAdmin1, "Giay uy quyen ky bien ban ban giao", "LEGAL");
        var sa = await TenantScenario.Ok(a.SigAdmin1.Post("/api/v1/core/signing-authorities", new { legalEntityId = t.LegalEntityId, userId = director,
            documentScope = "HANDOVER_MINUTES", authorizationDocNo = "UQ-BG-01/2026", documentId = authDoc, validFrom = Today }), Created);
        await TenantScenario.Ok(a.SigAdmin2.Post($"/api/v1/core/signing-authorities/{sa.Id}/approve"), Ok);
        Assert.Equal("VALIDATION_ERROR", (await head.Post($"/api/v1/hdo/items/{itemId}/minutes", new { rowVersion = Rv(drafting), handoverDate = Today,
            developerSignerUserId = director, signedDocumentId = scan })).ErrorCode);   // an open defect needs a remediation commitment
        var byHead = await TenantScenario.Ok(head.Post($"/api/v1/hdo/items/{itemId}/minutes", Minutes(drafting)), Ok);
        Assert.Equal($"[{cosmetic}]", byHead.Data.GetProperty("minutes")[0].GetProperty("outstandingDefectIdsJson").GetString());
        var minutes = byHead.Data.GetProperty("minutes")[0];
        Assert.Equal(("SIGNED", "WET_SCANNED"), (minutes.GetProperty("status").GetString(), minutes.GetProperty("signatureMethod").GetString()));
        Assert.Equal(("MINUTES_DRAFTING", "MINUTES_DRAFTING"), (Status(byHead), Of(await Unit(), "handover")));   // signed minutes are not a handover
        Assert.Equal("HDO_MINUTES_SIGNED", (await hm.Post($"/api/v1/hdo/items/{itemId}/minutes", Minutes(byHead))).ErrorCode);
        Assert.Equal("SOD_VIOLATION", (await head.Post($"/api/v1/hdo/items/{itemId}/complete", new { rowVersion = Rv(byHead) })).ErrorCode);
        var voided = await TenantScenario.Ok(hm.Post($"/api/v1/hdo/minutes/{minutes.GetProperty("id").GetInt64()}/void",
            new { reason = "Ghi nhầm người lập biên bản" }), Ok);
        var recorded = await TenantScenario.Ok(hm.Post($"/api/v1/hdo/items/{itemId}/minutes", Minutes(voided)), Ok);
        Assert.Equal(["SIGNED", "VOIDED"], recorded.Data.GetProperty("minutes").EnumerateArray().Select(x => x.GetProperty("status").GetString()).ToList());
        if (a.Docs is { } d3)
        {
            // generated again once signed: the readings of the signed minutes (not the voided ones), version 2 of the same document
            var signedMinutes = await HandoverMinutesDocumentAsync(d3, hdoTemplates.Minutes, hm, a.Pm, a, itemId, planNo,
                recorded.Data.GetProperty("minutes")[0]);
            Assert.Equal((blankMinutes!.DocumentId, 2), (signedMinutes.DocumentId, signedMinutes.VersionNo));
        }

        // a defect recorded after the minutes: the customer has not signed for it – new minutes needed (here it was a mistake: cancelled by another person)
        var late = await TenantScenario.Ok(hm.Post("/api/v1/hdo/defects", new { itemId, categoryCode = "HOAN_THIEN", description = "Ghi nhầm căn",
            blocksHandover = false }), Created);
        Assert.Equal("HDO_MINUTES_OUTDATED", (await head.Post($"/api/v1/hdo/items/{itemId}/complete", new { rowVersion = Rv(recorded) })).ErrorCode);
        Assert.Equal("FORBIDDEN", (await Step(hm, late.Id, "cancel", new { note = "Ghi nhầm căn khác" })).ErrorCode);
        Assert.Equal("CANCELLED", Status(await TenantScenario.Ok(Step(head, late.Id, "cancel", new { note = "Ghi nhầm căn khác" }), Ok)));

        // ------------------------------------------------------------------ completion re-checks on the handover date: missing money refuses it
        await TenantScenario.Ok(a.Controller.Post($"/api/v1/pay/allocations/{r3Manual}/reverse", new { reason = "Phiếu thu bị ngân hàng hoàn" }), Ok);
        var refused = await head.Post($"/api/v1/hdo/items/{itemId}/complete", new { rowVersion = Rv(recorded) });
        Assert.Equal("HDO_NOT_ELIGIBLE", refused.ErrorCode);
        Assert.Contains("FIN_DUE_PAID", refused.Body.ToString());
        Assert.Contains("shortfallAmount", refused.Body.ToString());
        Assert.Equal("MINUTES_DRAFTING", Of(await Unit(), "handover"));
        await TenantScenario.Ok(a.Collector.Post($"/api/v1/pay/receipts/{r3.Id}/allocations",
            new { lines = new[] { new { installmentId = a.DueInstallmentId, amount = a.DueAmount - 150_000_000m } }, note = "Ngân hàng ghi có lại" }), Ok);
        Assert.Equal("FORBIDDEN", (await hm.Post($"/api/v1/hdo/items/{itemId}/complete", new { rowVersion = Rv(recorded) })).ErrorCode);
        var withDefects = await TenantScenario.Ok(head.Post($"/api/v1/hdo/items/{itemId}/complete", new { rowVersion = Rv(recorded) }), Ok);
        Assert.Equal(("HANDED_OVER_WITH_DEFECTS", true), (Status(withDefects), withDefects.Data.GetProperty("isActive").GetBoolean()));
        Assert.Equal(await UserId(head), withDefects.Data.GetProperty("completedBy").GetInt64());
        unit = await Unit();
        Assert.Equal(("HANDED_OVER_WITH_DEFECTS", "HANDED_OVER", "NOT_STARTED", "CONTRACT_SIGNED"),
            (Of(unit, "handover"), Of(unit, "occupancy"), Of(unit, "warranty"), Of(unit, "sales")));   // warranty is a later slice (BQ-55)
        Assert.Equal("HDO_ITEM_CLOSED", (await hm.Post("/api/v1/hdo/defects", new { itemId, categoryCode = "DIEN", description = "Sau bàn giao" })).ErrorCode);
        Assert.Equal("HDO_DEFECT_IN_MINUTES", (await Step(tech, cosmetic, "cancel", new { note = "Không sửa nữa" })).ErrorCode);

        // the remaining defect is fixed and closed: the handover becomes HANDED_OVER, its date and completer unchanged
        await TenantScenario.Ok(Step(hm, cosmetic, "assign", new { responsibleUserId = techId }), Ok);
        await TenantScenario.Ok(Step(tech, cosmetic, "start", new { }), Ok);
        await TenantScenario.Ok(Step(tech, cosmetic, "fix", new { note = "Thay cánh cửa", photoDocumentIds = new[] { after } }), Ok);
        await TenantScenario.Ok(Step(head, cosmetic, "verify", new { pass = true }), Ok);
        Assert.Equal("HANDED_OVER_WITH_DEFECTS", Status(await TenantScenario.Ok(hm.Get($"/api/v1/hdo/items/{itemId}"), Ok)));   // DONE is not closed yet
        await TenantScenario.Ok(Step(head, cosmetic, "close", new { note = "Khách ký xác nhận đã khắc phục" }), Ok);
        var done = await TenantScenario.Ok(hm.Get($"/api/v1/hdo/items/{itemId}"), Ok);
        Assert.Equal(("HANDED_OVER", false), (Status(done), done.Data.GetProperty("isActive").GetBoolean()));
        Assert.Equal((withDefects.Data.GetProperty("actualHandoverAt").GetString(), await UserId(head)),
            (done.Data.GetProperty("actualHandoverAt").GetString(), done.Data.GetProperty("completedBy").GetInt64()));
        unit = await Unit();
        Assert.Equal(("HANDED_OVER", "HANDED_OVER"), (Of(unit, "handover"), Of(unit, "occupancy")));
        Assert.Equal(0, (await TenantScenario.Ok(a.Pm.Get($"/api/v1/prop/properties/{a.PropertyId}"), Ok)).Data.GetProperty("openDefectCount").GetInt32());
        Assert.Equal(3, done.Data.GetProperty("defects").GetArrayLength());
        Assert.Equal(1, done.Data.GetProperty("inspections").GetArrayLength());
        Assert.Equal("HANDED_OVER", Status(await TenantScenario.Ok(a.Director.Get($"/api/v1/sal/transactions/{tx}"), Ok)));
        var onHandover = (await TenantScenario.Ok(a.Collector.Get($"/api/v1/col/schedules?transactionId={tx}"), Ok)).Data.EnumerateArray().First()
            .GetProperty("installments").EnumerateArray().Single(x => x.GetProperty("triggerType").GetString() == "ON_HANDOVER");
        Assert.Equal((Today, "DUE"), (onHandover.GetProperty("dueDate").GetString(), onHandover.GetProperty("status").GetString()));
        Assert.Equal("INVALID_TRANSITION", (await hm.Post($"/api/v1/hdo/minutes/{recorded.Data.GetProperty("minutes")[0].GetProperty("id").GetInt64()}/void",
            new { reason = "Hủy sau hoàn tất" })).ErrorCode);
        var history = done.Data.GetProperty("history").EnumerateArray().Select(x => x.GetProperty("toStatus").GetString()).ToList();
        Assert.Equal(["PENDING_ELIGIBILITY", "NOT_ELIGIBLE", "ELIGIBLE", "AWAITING_REGISTRATION", "SCHEDULED", "NOTIFIED", "INSPECTING", "MINUTES_DRAFTING",
            "HANDED_OVER_WITH_DEFECTS", "HANDED_OVER"], history);
        var items = await TenantScenario.Ok(hm.Get($"/api/v1/hdo/items?planId={plan.Id}"), Ok);
        Assert.Equal(1, items.Data.GetProperty("total").GetInt64());
        Assert.Equal(1, (await TenantScenario.Ok(hm.Get($"/api/v1/hdo/plans/{plan.Id}"), Ok)).Data.GetProperty("handedOverCount").GetInt32());

        // ------------------------------------------------------------------ guards below the application
        await using (var rt = new SqlConnection(db.RuntimeConnectionString))
        {
            await rt.OpenAsync();
            await rt.ExecuteAsync($"EXEC {SqlCompat.SetSessionContextProcedure} N'TenantId', @TenantId; EXEC {SqlCompat.SetSessionContextProcedure} N'LegalEntityIds', @le;",
                new { a.TenantId, le = t.LegalEntityId.ToString() });
            async Task Throws(int number, string sql, object? p = null) =>
                Assert.Equal(number, (await Assert.ThrowsAsync<SqlException>(() => rt.ExecuteAsync(sql, p))).Number);
            await Throws(51111, "UPDATE hdo.HandoverItem SET Status = 'MINUTES_DRAFTING', IsActive = 1 WHERE Id = @itemId", new { itemId });
            await Throws(229, "DELETE FROM hdo.HandoverItem WHERE Id = @itemId", new { itemId });
            await Throws(230, "UPDATE hdo.HandoverItem SET PropertyId = PropertyId WHERE Id = @itemId", new { itemId });
            await Throws(229, "UPDATE hdo.EligibilityCheckResult SET Result = 'PASS' WHERE CheckId = @c", new { c = CheckId(noRule) });
            await Throws(229, "UPDATE hdo.HandoverItemStatusHistory SET Reason = N'sửa' WHERE ItemId = @itemId", new { itemId });
            await Throws(51114, "UPDATE hdo.EligibilityCheck SET Status = 'DRAFT' WHERE Id = @c", new { c = CheckId(noRule) });
            await Throws(230, "UPDATE hdo.HandoverMinutes SET HandoverDate = '2026-01-01' WHERE ItemId = @itemId", new { itemId });
            await Throws(51115, "UPDATE hdo.HandoverMinutes SET Status = 'VOIDED', VoidReason = N'x', VoidedBy = 1 WHERE ItemId = @itemId AND Status = 'SIGNED'",
                new { itemId });
            await Throws(51110, "UPDATE hdo.HandoverPlan SET Status = 'DRAFT' WHERE Id = @Id", new { plan.Id });
            await Throws(230, "UPDATE hdo.Defect SET BlocksHandover = 0 WHERE Id = @blocking", new { blocking });
            await Throws(51116, "UPDATE hdo.Defect SET Status = 'IN_PROGRESS' WHERE Id = @blocking", new { blocking });
            await Throws(229, "UPDATE hdo.DefectAction SET Note = N'sửa' WHERE DefectId = @blocking", new { blocking });
            await Throws(229, "DELETE FROM hdo.Photo WHERE EntityType = 'DEFECT' AND EntityId = @cosmetic", new { cosmetic });
            await Throws(51117, "UPDATE hdo.InspectionResult SET Note = N'sửa' WHERE InspectionId = @Id", new { insp.Id });
            await Throws(51117, "UPDATE hdo.Inspection SET Outcome = 'PASS' WHERE Id = @Id", new { insp.Id });
            await Throws(51118, "UPDATE hdo.ChecklistTemplate SET TemplateName = N'sửa' WHERE Id = @Id", new { tpl.Id });
            await Throws(51118, "UPDATE hdo.ChecklistTemplateItem SET ItemName = N'sửa' WHERE TemplateId = @Id", new { tpl.Id });
            await Throws(230, "UPDATE prop.Property SET OpenDefectCount = 5 WHERE Id = @PropertyId", new { a.PropertyId });
        }

        await using var sys = new SqlConnection(db.SystemConnectionString);
        await sys.OpenAsync();
        await sys.ExecuteAsync($"EXEC {SqlCompat.SetSessionContextProcedure} N'IsSystem', 1");
        var events = (await sys.QueryAsync<string>("SELECT EventType FROM core.OutboxMessage WHERE TenantId = @TenantId AND EventType LIKE 'Handover.%'",
            new { a.TenantId })).ToList();
        Assert.Equal(["Handover.Completed", "Handover.DefectRecorded", "Handover.DefectRecorded", "Handover.DefectRecorded", "Handover.DefectsCleared",
            "Handover.EligibilityConfirmed", "Handover.EligibilityConfirmed"], events.Order().ToList());
        var changes = (await sys.QueryAsync<string>($"""
            SELECT {SqlCompat.JsonValue("PayloadJson", "$.toStatus")} FROM core.OutboxMessage WHERE TenantId = @TenantId AND EventType = 'Transaction.StatusChanged'
            """, new { a.TenantId })).ToList();
        Assert.Contains("HANDED_OVER", changes);
    }
}
