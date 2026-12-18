using Dapper;

namespace LandBase.IntegrationTests;

/// <summary>
/// Sprint 27 (M14 slice 1, ADR-034), continuing the signed contract of the Sprint 13 scenario: a milestone of the project is planned, reported by
/// the site with the acceptance record, sent back, reported again and confirmed by another person (not the reporter); the open MILESTONE
/// installment with that code becomes due on the confirmation date and Milestone.Confirmed is published. A confirmed milestone is final.
/// </summary>
public sealed partial class SalesTests
{
    private async Task MilestoneFlowAsync(HandoverArrange a)
    {
        var t = a.T;
        var tx = a.TransactionId;
        // The scenario's payment plan has no milestone line: its ON_CERTIFICATE installment is re-tagged as the contract line "xong móng"
        // (what signing a plan with a MILESTONE line stores – ContractScheduleLine.MilestoneCode).
        var tagged = await db.AsTenantAdminAsync(a.TenantId, [t.LegalEntityId], c => c.QuerySingleAsync<long>("""
            DECLARE @ids TABLE (Id bigint);
            UPDATE i SET TriggerType = 'MILESTONE', MilestoneCode = 'XONG_MONG' OUTPUT INSERTED.Id INTO @ids
            FROM col.Installment i JOIN col.PaymentSchedule s ON s.Id = i.ScheduleId
            WHERE s.TransactionId = @tx AND s.IsCurrent = 1 AND i.TriggerType = 'ON_CERTIFICATE';
            SELECT Id FROM @ids;
            """, new { tx }));
        var siteRole = await RoleAsync(t, "OPS_SITE", "prj.project.view", "doc.document.view", "doc.document.upload", "ops.milestone.view", "ops.milestone.manage",
            "ops.milestone.report");
        var pmRole = await RoleAsync(t, "OPS_PM", "prj.project.view", "ops.milestone.view", "ops.milestone.report", "ops.milestone.confirm");
        var site = await UserWithRoleAsync(t, "opssite", siteRole);
        var pmo = await UserWithRoleAsync(t, "opspm", pmRole);
        await pmo.StepUp(TenantScenario.NewPassword);
        var project = (await TenantScenario.Ok(a.Pm.Get($"/api/v1/prop/properties/{a.PropertyId}"), Ok)).Data.GetProperty("projectId").GetInt64();
        var record = (await TenantScenario.Ok(site.Upload("/api/v1/doc/documents", "bb-mong.pdf", DocumentTests.Pdf("BB nghiem thu mong"),
            new Dictionary<string, string> { ["title"] = "Biên bản nghiệm thu móng", ["category"] = "EVIDENCE", ["confidentiality"] = "INTERNAL" }), Created)).Id;

        var m = await TenantScenario.Ok(site.Post("/api/v1/ops/milestones", new { projectId = project, milestoneCode = "xong_mong", milestoneName = "Hoàn thành móng",
            plannedDate = Today }), Created);
        Assert.Equal(("XONG_MONG", "PLANNED"), (m.Data.GetProperty("milestoneCode").GetString(), Status(m)));
        Assert.Equal(System.Net.HttpStatusCode.Conflict, (await site.Post("/api/v1/ops/milestones", new { projectId = project, milestoneCode = "XONG_MONG",
            milestoneName = "Trùng" })).Status);
        Assert.Equal("VALIDATION_ERROR", (await site.Post($"/api/v1/ops/milestones/{m.Id}/report", new { rowVersion = Rv(m), reachedDate = Today })).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await site.Post($"/api/v1/ops/milestones/{m.Id}/report", new { rowVersion = Rv(m),
            reachedDate = BusinessToday.AddDays(1).ToString("yyyy-MM-dd"), evidenceDocumentId = record })).ErrorCode);
        m = await TenantScenario.Ok(site.Post($"/api/v1/ops/milestones/{m.Id}/report", new { rowVersion = Rv(m), reachedDate = Today, evidenceDocumentId = record }), Ok);
        Assert.Equal("REPORTED", Status(m));
        Assert.Equal("FORBIDDEN", (await site.Post($"/api/v1/ops/milestones/{m.Id}/confirm", new { rowVersion = Rv(m) })).ErrorCode);
        m = await TenantScenario.Ok(pmo.Post($"/api/v1/ops/milestones/{m.Id}/send-back", new { rowVersion = Rv(m), reason = "Thiếu chữ ký tư vấn giám sát" }), Ok);
        Assert.Equal("PLANNED", Status(m));

        // Reported by the PM this time: the PM cannot confirm their own report; a second person is needed. Report again by the site.
        m = await TenantScenario.Ok(pmo.Post($"/api/v1/ops/milestones/{m.Id}/report", new { rowVersion = Rv(m), reachedDate = Today, evidenceDocumentId = record }), Ok);
        Assert.Equal("OPS_SELF_CONFIRM", (await pmo.Post($"/api/v1/ops/milestones/{m.Id}/confirm", new { rowVersion = Rv(m) })).ErrorCode);
        m = await TenantScenario.Ok(pmo.Post($"/api/v1/ops/milestones/{m.Id}/send-back", new { rowVersion = Rv(m), reason = "Để công trường báo cáo" }), Ok);
        m = await TenantScenario.Ok(site.Post($"/api/v1/ops/milestones/{m.Id}/report", new { rowVersion = Rv(m), reachedDate = Today, evidenceDocumentId = record }), Ok);
        m = await TenantScenario.Ok(pmo.Post($"/api/v1/ops/milestones/{m.Id}/confirm", new { rowVersion = Rv(m) }), Ok);
        Assert.Equal(("CONFIRMED", 1), (Status(m), m.Data.GetProperty("installmentsDated").GetInt32()));
        var inst = (await TenantScenario.Ok(a.Collector.Get($"/api/v1/col/schedules?transactionId={tx}"), Ok)).Data.EnumerateArray().First()
            .GetProperty("installments").EnumerateArray().Single(x => x.GetProperty("id").GetInt64() == tagged);
        Assert.Equal(Today, inst.GetProperty("dueDate").GetString());
        Assert.Equal("INVALID_TRANSITION", (await site.Post($"/api/v1/ops/milestones/{m.Id}/cancel", new { rowVersion = Rv(m), reason = "Hủy sau xác nhận" })).ErrorCode);
        var events = await db.AsTenantAdminAsync(a.TenantId, [t.LegalEntityId], c => c.QuerySingleAsync<int>(
            "SELECT COUNT(*) FROM core.OutboxMessage WHERE TenantId = @TenantId AND EventType = 'Milestone.Confirmed';", new { a.TenantId }));
        Assert.Equal(1, events);
    }
}
