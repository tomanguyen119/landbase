using Dapper;
using Microsoft.Data.SqlClient;
using LandBase.Platform.Abstractions;

namespace LandBase.IntegrationTests;

/// <summary>
/// Sprint 20 end-to-end (M13 slice 1, ADR-027): tickets of a customer of the legal entity, deadlines from the approved CS_TICKET_SLA at creation,
/// NEW → ASSIGNED → IN_PROGRESS ⇄ WAITING_CUSTOMER → RESOLVED → CLOSED only with the customer's confirmation, reopen counted, cancel with a reason;
/// a complaint about a unit moves the unit's open-complaint counter.
/// </summary>
public sealed partial class SalesTests
{
    [SkippableFact]
    public async Task Customer_tickets_follow_the_service_flow_and_close_only_on_confirmation()
    {
        Skip.IfNot(db.Available, Skip_);
        var (t, tenantId, _, _, _, _, maker, approver, project, _, units, _, custA, _) = await ArrangeAsync(1);
        var unit = units[0];
        var agentRole = await RoleAsync(t, "CS_AGENT", "prj.project.view", "prop.property.view", "cs.ticket.view", "cs.ticket.create", "cs.ticket.manage");
        var viewRole = await RoleAsync(t, "CS_VIEW", "cs.ticket.view");
        var agentId = await TenantScenario.CreateUser(t.Admin, "csagent", t.LegalEntityId);
        await TenantScenario.Ok(t.Admin.Post($"/api/v1/core/users/{agentId}/role-assignments",
            new { roleId = agentRole, scope = new { v = 1, legalEntityIds = new[] { t.LegalEntityId } } }), Created);
        await t.ApproveAllPendingAsync(t.Admin2);
        var agent = await t.SignInAsync(Api, "csagent");
        agent.LegalEntityHeader = t.LegalEntityId.ToString();
        var viewer = await UserWithRoleAsync(t, "csview", viewRole);

        // No SLA rule yet: the ticket has no deadline (not blocking).
        var noSla = await TenantScenario.Ok(agent.Post("/api/v1/cs/tickets", new { customerId = custA, category = "INQUIRY", channel = "HOTLINE",
            subject = "Hỏi tiến độ", description = "Khách hỏi tiến độ xây dựng" }), Created);
        Assert.Equal(System.Text.Json.JsonValueKind.Null, noSla.Data.GetProperty("resolutionDueAt").ValueKind);

        await ApproveRuleAsync(maker, approver, t, "CS_TICKET_SLA", new { byPriority = new Dictionary<string, object> { ["URGENT"] = new { firstResponseHours = 2, resolutionHours = 48 } } });

        // ------------------------------------------------------------------ a complaint about the unit, urgent: deadlines fixed at creation
        var body = new { customerId = custA, propertyId = (long?)unit, category = "COMPLAINT", priority = "URGENT", channel = "ZALO",
            subject = "Thấm trần phòng ngủ", description = "Khách báo trần phòng ngủ bị thấm sau mưa", assignedUserId = (long?)null };
        Assert.Equal("FORBIDDEN", (await viewer.Post("/api/v1/cs/tickets", body)).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await agent.Post("/api/v1/cs/tickets", body with { customerId = 999999999 })).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await agent.Post("/api/v1/cs/tickets", body with { assignedUserId = 999999999 })).ErrorCode);
        var tk = await TenantScenario.Ok(agent.Post("/api/v1/cs/tickets", body), Created);
        Assert.Equal(("NEW", project), (tk.Data.GetProperty("status").GetString(), tk.Data.GetProperty("projectId").GetInt64()));
        Assert.InRange(tk.Data.GetProperty("firstResponseDueAt").GetDateTime(), DateTime.UtcNow.AddMinutes(110), DateTime.UtcNow.AddMinutes(130));
        Assert.InRange(tk.Data.GetProperty("resolutionDueAt").GetDateTime(), DateTime.UtcNow.AddHours(47), DateTime.UtcNow.AddHours(49));
        async Task<int> ComplaintsAsync() =>
            (await TenantScenario.Ok(agent.Get($"/api/v1/prop/properties/{unit}"), Ok)).Data.GetProperty("openComplaintCount").GetInt32();
        Assert.Equal(1, await ComplaintsAsync());

        // ------------------------------------------------------------------ flow
        Assert.Equal("INVALID_TRANSITION", (await agent.Post($"/api/v1/cs/tickets/{tk.Id}/resolve", new { rowVersion = Rv(tk), content = "Đã xử lý" })).ErrorCode);
        tk = await TenantScenario.Ok(agent.Post($"/api/v1/cs/tickets/{tk.Id}/assign", new { assignedUserId = agentId, rowVersion = Rv(tk) }), Ok);
        Assert.Equal("ASSIGNED", tk.Data.GetProperty("status").GetString());
        tk = await TenantScenario.Ok(agent.Post($"/api/v1/cs/tickets/{tk.Id}/start", new { rowVersion = Rv(tk) }), Ok);
        Assert.Equal(System.Text.Json.JsonValueKind.Null, tk.Data.GetProperty("firstRespondedAt").ValueKind);   // starting is not answering
        tk = await TenantScenario.Ok(agent.Post($"/api/v1/cs/tickets/{tk.Id}/comments", new { content = "Đã gọi kỹ thuật kiểm tra", isInternal = true }), Ok);
        Assert.Equal(System.Text.Json.JsonValueKind.Null, tk.Data.GetProperty("firstRespondedAt").ValueKind);
        Assert.Equal("VALIDATION_ERROR", (await agent.Post($"/api/v1/cs/tickets/{tk.Id}/wait-customer", new { rowVersion = Rv(tk) })).ErrorCode);
        tk = await TenantScenario.Ok(agent.Post($"/api/v1/cs/tickets/{tk.Id}/wait-customer", new { rowVersion = Rv(tk), content = "Hẹn khách thời gian kiểm tra" }), Ok);
        Assert.NotEqual(System.Text.Json.JsonValueKind.Null, tk.Data.GetProperty("firstRespondedAt").ValueKind);
        tk = await TenantScenario.Ok(agent.Post($"/api/v1/cs/tickets/{tk.Id}/start", new { rowVersion = Rv(tk), content = "Khách hẹn 9h sáng mai" }), Ok);
        tk = await TenantScenario.Ok(agent.Post($"/api/v1/cs/tickets/{tk.Id}/resolve", new { rowVersion = Rv(tk), content = "Đã chống thấm lại mái" }), Ok);
        Assert.Equal("RESOLVED", tk.Data.GetProperty("status").GetString());
        Assert.Equal(1, await ComplaintsAsync());                                    // resolved is not closed: still open until the customer confirms

        // The customer does not accept: reopened (counted), resolved again, closed with the confirmation channel and a rating.
        Assert.Equal("VALIDATION_ERROR", (await agent.Post($"/api/v1/cs/tickets/{tk.Id}/reopen", new { rowVersion = Rv(tk), content = "x" })).ErrorCode);
        tk = await TenantScenario.Ok(agent.Post($"/api/v1/cs/tickets/{tk.Id}/reopen", new { rowVersion = Rv(tk), content = "Khách báo vẫn còn thấm" }), Ok);
        Assert.Equal((1, "IN_PROGRESS"), (tk.Data.GetProperty("reopenCount").GetInt32(), tk.Data.GetProperty("status").GetString()));
        tk = await TenantScenario.Ok(agent.Post($"/api/v1/cs/tickets/{tk.Id}/resolve", new { rowVersion = Rv(tk), content = "Thay tấm trần và chống thấm" }), Ok);
        Assert.Equal("VALIDATION_ERROR", (await agent.Post($"/api/v1/cs/tickets/{tk.Id}/close", new { rowVersion = Rv(tk), customerRating = 4 })).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await agent.Post($"/api/v1/cs/tickets/{tk.Id}/close", new { rowVersion = Rv(tk), confirmationChannel = "HOTLINE",
            customerRating = 6 })).ErrorCode);
        tk = await TenantScenario.Ok(agent.Post($"/api/v1/cs/tickets/{tk.Id}/close", new { rowVersion = Rv(tk), confirmationChannel = "HOTLINE", customerRating = 4,
            customerFeedback = "Xử lý nhanh" }), Ok);
        Assert.Equal("CLOSED", tk.Data.GetProperty("status").GetString());
        Assert.Equal(0, await ComplaintsAsync());
        Assert.Equal("CS_TICKET_NOT_OPEN", (await agent.Post($"/api/v1/cs/tickets/{tk.Id}/comments", new { content = "Thêm" })).ErrorCode);
        var actions = tk.Data.GetProperty("activities").EnumerateArray().Select(a => a.GetProperty("actionType").GetString()).ToList();
        Assert.Equal(["CREATE", "ASSIGN", "START", "COMMENT", "WAIT_CUSTOMER", "START", "RESOLVE", "REOPEN", "RESOLVE", "CLOSE"], actions);

        // ------------------------------------------------------------------ cancel: open tickets only, with a reason; the counter follows
        var c2 = await TenantScenario.Ok(agent.Post("/api/v1/cs/tickets", body with { subject = "Tiếng ồn", assignedUserId = agentId }), Created);
        Assert.Equal(("ASSIGNED", 1), (c2.Data.GetProperty("status").GetString(), await ComplaintsAsync()));
        Assert.Equal("VALIDATION_ERROR", (await agent.Post($"/api/v1/cs/tickets/{c2.Id}/cancel", new { rowVersion = Rv(c2) })).ErrorCode);
        c2 = await TenantScenario.Ok(agent.Post($"/api/v1/cs/tickets/{c2.Id}/cancel", new { rowVersion = Rv(c2), content = "Trùng ticket đã có" }), Ok);
        Assert.Equal(("CANCELLED", 0), (c2.Data.GetProperty("status").GetString(), await ComplaintsAsync()));

        var list = await TenantScenario.Ok(viewer.Get($"/api/v1/cs/tickets?customerId={custA}"), Ok);
        Assert.Equal(3, list.Data.GetProperty("total").GetInt64());
        Assert.Equal(1, (await TenantScenario.Ok(viewer.Get("/api/v1/cs/tickets?category=COMPLAINT&status=CLOSED"), Ok)).Data.GetProperty("total").GetInt64());

        // ------------------------------------------------------------------ guards below the application
        await using var rt = new SqlConnection(db.RuntimeConnectionString);
        await rt.OpenAsync();
        await rt.ExecuteAsync($"EXEC {SqlCompat.SetSessionContextProcedure} N'TenantId', @tenantId; EXEC {SqlCompat.SetSessionContextProcedure} N'LegalEntityIds', @le;",
            new { tenantId, le = t.LegalEntityId.ToString() });
        async Task Throws(int number, string sql, object? p = null) =>
            Assert.Equal(number, (await Assert.ThrowsAsync<SqlException>(() => rt.ExecuteAsync(sql, p))).Number);
        await Throws(51140, "UPDATE cs.Ticket SET Status = 'IN_PROGRESS' WHERE Id = @Id", new { tk.Id });
        await Throws(230, "UPDATE cs.Ticket SET ResolutionDueAt = NULL WHERE Id = @Id", new { tk.Id });
        await Throws(229, "DELETE FROM cs.TicketActivity WHERE TicketId = @Id", new { tk.Id });
    }
}
