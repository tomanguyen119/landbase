using Dapper;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Notifications;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace LandBase.IntegrationTests;

/// <summary>
/// ADR-081 on the real sales chain built by the contract test: automation rules on hold created, deposit paid, contract signed, receipt confirmed and
/// property status changed fire from the events that chain wrote; the schedule triggers (hold expiring, installment due / overdue, handover
/// appointment) scan without error in a dry-run.
/// </summary>
public sealed partial class SalesTests
{
    private async Task AutomationEventFlowAsync(HandoverArrange a)
    {
        var t = a.T;
        var le = t.LegalEntityId;
        var authorRole = await RoleAsync(t, "AUTO_SALES_AUTHOR", "automation.rule.view", "automation.rule.manage");
        var activatorRole = await RoleAsync(t, "AUTO_SALES_ACT", "automation.rule.view", "automation.rule.activate");
        var author = await UserWithRoleAsync(t, "autoauthor", authorRole);
        var activator = await UserWithRoleAsync(t, "autoactivator", activatorRole);
        await activator.StepUp(TenantScenario.NewPassword);
        var activatorId = (await activator.Get("/api/v1/auth/me")).Data.GetProperty("userId").GetInt64();
        var pmId = (await a.Pm.Get("/api/v1/auth/me")).Data.GetProperty("userId").GetInt64();

        async Task<long> ActiveAsync(string trigger, object action, object? condition = null, int? offset = null)
        {
            var r = await TenantScenario.Ok(author.Post("/api/v1/automation/rules", new { legalEntityId = le, name = "Tự động " + trigger, triggerCode = trigger,
                triggerOffset = offset, condition, actions = new[] { action } }), Created);
            await TenantScenario.Ok(author.Post($"/api/v1/automation/rules/{r.Id}/submit"), Ok);
            await TenantScenario.Ok(activator.Post($"/api/v1/automation/rules/{r.Id}/activate"), Ok);
            return r.Id;
        }
        object Notify(string title) => new { type = "NOTIFY", recipient = "USER", userId = pmId, title };

        var rules = new Dictionary<string, long>
        {
            ["HOLD_CREATED"] = await ActiveAsync("HOLD_CREATED", new { type = "NOTIFY", recipient = "ROLE", roleCode = "AUTO_SALES_ACT", title = "Giữ chỗ {transaction_no}" }),
            ["DEPOSIT_PAID"] = await ActiveAsync("DEPOSIT_PAID", Notify("Đã nhận cọc {transaction_no}")),
            ["CONTRACT_SIGNED"] = await ActiveAsync("CONTRACT_SIGNED", Notify("Đã ký hợp đồng {contract_no}")),
            ["RECEIPT_CONFIRMED"] = await ActiveAsync("RECEIPT_CONFIRMED", Notify("Phiếu thu {receipt_no} đã xác nhận")),
            ["PROPERTY_STATUS_CHANGED"] = await ActiveAsync("PROPERTY_STATUS_CHANGED", Notify("Căn {property_code}: {from_status} → {to_status}"),
                new { op = "AND", items = new[] { new { field = "to_status", @operator = "EQ", value = "HOLD" } } }),
        };
        Assert.Equal("VALIDATION_ERROR", (await author.Post("/api/v1/automation/rules", new { legalEntityId = le, name = "x", triggerCode = "PROPERTY_STATUS_CHANGED",
            actions = new[] { new { type = "CREATE_TASK", assignee = "OWNER", subject = "x" } } })).ErrorCode);             // a unit has no owner / customer

        // The chain happened before the rules existed: count it as after activation, then run the engine for this tenant.
        await db.AsTenantAdminAsync(a.TenantId, [le], c => c.ExecuteAsync(
            "UPDATE core.AutomationRuleVersion SET ActivatedAt = DATEADD(DAY, -2, ActivatedAt) WHERE Status = 'ACTIVE';"));
        await using (var scope = Api.Services.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<ScopedDataContextAccessor>().Set(DataContext.System(null, "test-automation-rules"));
            var summary = await scope.ServiceProvider.GetRequiredService<AutomationRuleJob>().RunAsync(a.TenantId, default);
            Assert.True(summary.Executed >= 5, summary.ToString());
        }
        await using var sys = new SqlConnection(db.SystemConnectionString);
        await sys.OpenAsync();
        await sys.ExecuteAsync($"EXEC {SqlCompat.SetSessionContextProcedure} N'IsSystem', 1");
        var rows = (await sys.QueryAsync<(long RuleId, long EntityId, string Status, string? Reason)>(
            "SELECT RuleId, EntityId, Status, Reason FROM core.AutomationExecution WHERE TenantId = @TenantId", new { a.TenantId })).ToList();
        foreach (var (code, id) in rules)
            Assert.True(rows.Any(r => r.RuleId == id && r.Status == "DONE"), $"{code}: {string.Join("; ", rows)}");
        Assert.Contains(rows, r => r.RuleId == rules["CONTRACT_SIGNED"] && r.EntityId == a.ContractId);
        Assert.Contains(rows, r => r.RuleId == rules["RECEIPT_CONFIRMED"] && r.EntityId == a.Receipt1);
        Assert.Contains(rows, r => r.RuleId == rules["PROPERTY_STATUS_CHANGED"] && r.Status == "SKIPPED_CONDITION");       // other status changes
        var notes = (await sys.QueryAsync<(long UserId, string Title)>(
            "SELECT UserId, Title FROM core.Notification WHERE TenantId = @TenantId AND Category = 'AUTOMATION'", new { a.TenantId })).ToList();
        Assert.Contains(notes, n => n.UserId == activatorId && n.Title.StartsWith("Giữ chỗ "));                                  // ROLE recipient
        Assert.Contains(notes, n => n.UserId == pmId && n.Title.StartsWith("Đã ký hợp đồng "));
        Assert.DoesNotContain(notes, n => n.Title.Contains('{'));                                                           // every placeholder filled

        // Schedule triggers scan in a dry-run (no execution rows, no messages).
        var before = rows.Count;
        foreach (var (trigger, offset) in new[] { ("HOLD_EXPIRING", 24), ("INSTALLMENT_DUE_SOON", 3), ("INSTALLMENT_OVERDUE", 1), ("HANDOVER_APPOINTMENT_UPCOMING", 1) })
        {
            var r = await TenantScenario.Ok(author.Post("/api/v1/automation/rules", new { legalEntityId = le, name = "Thử " + trigger, triggerCode = trigger,
                triggerOffset = offset, actions = new[] { Notify("Nhắc") } }), Created);
            var dry = await TenantScenario.Ok(author.Post($"/api/v1/automation/rules/{r.Id}/dry-run"), Ok);
            Assert.Equal("SCHEDULE", dry.Data.GetProperty("kind").GetString());
        }
        Assert.Equal(before, await sys.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM core.AutomationExecution WHERE TenantId = @TenantId", new { a.TenantId }));
        // Pause the rules so later steps of the chain test are not acted on.
        foreach (var id in rules.Values) await TenantScenario.Ok(author.Post($"/api/v1/automation/rules/{id}/pause"), Ok);
    }
}
