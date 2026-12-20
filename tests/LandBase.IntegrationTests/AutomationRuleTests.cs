using System.Net;
using Dapper;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Notifications;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace LandBase.IntegrationTests;

/// <summary>
/// ADR-081 end-to-end: tenant-configured automation rules "khi [sự kiện] và [điều kiện] thì [hành động]" – CRM and customer-service triggers fire,
/// AND/OR conditions, four-eyes activation, forbidden actions refused, consent blocks marketing, idempotent execution, delayed actions re-checked,
/// loop protection, rate limit, pause, dry-run without side effects and tenant isolation.
/// </summary>
[Collection(SqlCollection.Name)]
public sealed class AutomationRuleTests(SqlFixture db)
{
    private const string Skip_ = $"{SqlFixture.EnvVar} not set";
    private ApiFactory Api => db.Api;
    private static readonly HttpStatusCode Created = HttpStatusCode.Created, Ok = HttpStatusCode.OK;
    private static string Today => DateTime.UtcNow.AddHours(7).ToString("yyyy-MM-dd");

    internal sealed record Exec(long Id, long RuleId, long EntityId, string EntityType, short ActionNo, string ActionType, string Status, string? Reason,
        string EventKey, string? ResultRef);

    private async Task<long> RoleAsync(TenantScenario t, string code, params string[] permissions) =>
        (await TenantScenario.Ok(t.Admin.Post("/api/v1/core/roles", new { code, name = code, permissions }), Created)).Id;

    private async Task<(ApiUser User, long Id)> UserWithRoleAsync(TenantScenario t, string name, long roleId, long le)
    {
        var id = await TenantScenario.CreateUser(t.Admin, name, le);
        await TenantScenario.Ok(t.Admin.Post($"/api/v1/core/users/{id}/role-assignments",
            new { roleId, scope = new { v = 1, legalEntityIds = new[] { le } } }), Created);
        await t.ApproveAllPendingAsync(t.Admin2);
        var u = await t.SignInAsync(Api, name);
        u.LegalEntityHeader = le.ToString();
        return (u, id);
    }

    private static async Task ApproveRuleAsync(ApiUser maker, ApiUser approver, long le, string ruleCode, object value)
    {
        var v = await TenantScenario.Ok(maker.Post("/api/v1/core/rules/versions", new { ruleCode, scopeLegalEntityId = le, value,
            legalReference = "Luật BVDLCN 91/2025/QH15, Nghị định 356/2025/NĐ-CP – quyết định nội bộ (test)", effectiveFrom = Today }), Created);
        await TenantScenario.Ok(maker.Post($"/api/v1/core/rules/versions/{v.Id}/submit"), Ok);
        await TenantScenario.Ok(approver.Post($"/api/v1/core/rules/versions/{v.Id}/approve"), Ok);
    }

    private static object Consent(string purpose) => new { purposeCode = purpose, policyVersion = "2026.1", granted = true, channel = "PAPER" };
    private static string Rv(ApiUser.Result r) => r.Data.GetProperty("rowVersion").GetString()!;

    /// <summary>Author creates and submits, the activator (another person, stepped up) activates.</summary>
    private static async Task<long> ActivateNewAsync(ApiUser author, ApiUser activator, object body)
    {
        var r = await TenantScenario.Ok(author.Post("/api/v1/automation/rules", body), Created);
        await TenantScenario.Ok(author.Post($"/api/v1/automation/rules/{r.Id}/submit"), Ok);
        var a = await TenantScenario.Ok(activator.Post($"/api/v1/automation/rules/{r.Id}/activate"), Ok);
        Assert.Equal("ACTIVE", a.Data.GetProperty("status").GetString());
        return r.Id;
    }

    private async Task<AutomationEngineSummary> RunEngineAsync(long tenantId)
    {
        await using var scope = Api.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ScopedDataContextAccessor>().Set(DataContext.System(null, "test-automation-rules"));
        return await scope.ServiceProvider.GetRequiredService<AutomationRuleJob>().RunAsync(tenantId, default);
    }

    private async Task<List<Exec>> ExecutionsAsync(long tenantId)
    {
        await using var sys = await SystemAsync();
        return (await sys.QueryAsync<Exec>("""
            SELECT Id, RuleId, EntityId, EntityType, ActionNo, ActionType, Status, Reason, EventKey, ResultRef
            FROM core.AutomationExecution WHERE TenantId = @tenantId ORDER BY Id;
            """, new { tenantId })).ToList();
    }

    private async Task<long> TenantIdAsync(TenantScenario t)
    {
        await using var sys = await SystemAsync();
        return await sys.ExecuteScalarAsync<long>("SELECT Id FROM core.Tenant WHERE TenantCode = @Code", new { t.Code });
    }

    /// <summary>Makes a waiting (delayed) execution due now – what the clock would do after the delay.</summary>
    private Task BackdateAsync(long tenantId, long le, IEnumerable<long> ids) =>
        db.AsTenantAdminAsync(tenantId, [le], c => c.ExecuteAsync(
            "UPDATE core.AutomationExecution SET RunAt = DATEADD(MINUTE, -1, SYSUTCDATETIME()) WHERE Id IN @ids AND Status = 'PENDING';", new { ids }));

    [SkippableFact]
    public async Task Automation_rules_fire_on_crm_and_ticket_events_with_conditions_consent_delay_loop_and_rate_limits()
    {
        Skip.IfNot(db.Available, Skip_);
        var t = await TenantScenario.CreateAsync(db, Api);
        var tenantId = await TenantIdAsync(t);
        var le = t.LegalEntityId;
        var salesRole = await RoleAsync(t, "SALES", "prj.project.view", "crm.customer.view", "crm.customer.create", "crm.customer.update",
            "crm.consent.view", "crm.consent.manage", "crm.lead.view", "crm.lead.create", "crm.lead.update", "crm.lead.assign", "crm.lead.convert",
            "crm.opportunity.view", "crm.opportunity.manage", "crm.activity.view", "crm.activity.manage", "cs.ticket.view", "cs.ticket.create",
            "cs.ticket.manage");
        var authorRole = await RoleAsync(t, "AUTO_AUTHOR", "automation.rule.view", "automation.rule.manage");
        var activatorRole = await RoleAsync(t, "AUTO_ACTIVATOR", "automation.rule.view", "automation.rule.manage", "automation.rule.activate");
        await TenantScenario.Ok(t.Admin.Post("/api/v1/wf/definitions", new { workflowCode = "RULE_CRM", workflowName = "Duyệt quy tắc CRM",
            documentType = "BUSINESS_RULE", variant = "CRM", priority = 0,
            steps = new[] { new { stepNo = 1, stepName = "DPO", approvalMode = "ANY", approverType = "ROLE", approverRoleId = t.ApproverRoleId } } }), Created);
        var (sales, salesId) = await UserWithRoleAsync(t, "sales", salesRole, le);
        var (author, _) = await UserWithRoleAsync(t, "author", authorRole, le);
        var (activator, _) = await UserWithRoleAsync(t, "activator", activatorRole, le);
        var (activator2, _) = await UserWithRoleAsync(t, "activator2", activatorRole, le);
        var maker = await t.SignInAsync(Api, "maker");
        var approver = await t.SignInAsync(Api, "approver");
        await approver.StepUp(TenantScenario.NewPassword);

        // Consent purposes: CONTRACT covers service messages of automations, MARKETING is required for marketing ones.
        await ApproveRuleAsync(maker, approver, le, "CRM_CONSENT_PURPOSES", new { policyVersion = "2026.1", purposes = new object[]
        {
            new { code = "CONTRACT", name = "Giao kết và thực hiện hợp đồng", requiredFor = new[] { "CUSTOMER_CREATE", "LEAD_CONVERT", "AUTOMATION_SERVICE" } },
            new { code = "MARKETING", name = "Tiếp thị", requiredFor = new[] { "AUTOMATION_MARKETING" } },
        } });
        await ApproveRuleAsync(maker, approver, le, "CRM_LEAD_ASSIGNMENT", new { firstContactSlaMinutes = 30 });

        // ------------------------------------------------------------------ permissions, catalogue, validation, forbidden actions
        Assert.Equal("FORBIDDEN", (await sales.Get("/api/v1/automation/rules")).ErrorCode);
        var catalog = await TenantScenario.Ok(author.Get("/api/v1/automation/catalog"), Ok);
        var codes = catalog.Data.GetProperty("triggers").EnumerateArray().Select(x => x.GetProperty("code").GetString()).ToHashSet();
        foreach (var code in new[] { "LEAD_CREATED", "LEAD_ASSIGNED", "LEAD_STATUS_CHANGED", "LEAD_CONVERTED", "LEAD_FIRST_CONTACT_OVERDUE", "HOLD_CREATED",
                     "HOLD_EXPIRING", "DEPOSIT_PAID", "CONTRACT_SIGNED", "INSTALLMENT_DUE_SOON", "INSTALLMENT_OVERDUE", "RECEIPT_CONFIRMED", "TICKET_CREATED",
                     "TICKET_SLA_NEAR_BREACH", "HANDOVER_APPOINTMENT_UPCOMING", "PROPERTY_STATUS_CHANGED" })
            Assert.Contains(code, codes);
        Assert.Equal(new[] { "CREATE_TASK", "NOTIFY", "SEND_MESSAGE", "SET_FIELD" }, catalog.Data.GetProperty("actionTypes").EnumerateArray().Select(x => x.GetString()!).Order());

        object Rule(string name, string trigger, object? condition, object[] actions, int? maxPerHour = null, int? offset = null) =>
            new { legalEntityId = le, name, triggerCode = trigger, triggerOffset = offset, condition, actions, maxPerHour };
        object NotifyUser(string title, int delay = 0) => new { type = "NOTIFY", recipient = "USER", userId = salesId, title, delayMinutes = delay };

        foreach (var forbidden in new[] { "APPROVE", "CHANGE_PRICE", "POST_LEDGER", "TRANSFER_MONEY", "SET_PROPERTY_STATUS", "DELETE", "SQL" })
            Assert.Equal("AUTOMATION_ACTION_NOT_ALLOWED", (await author.Post("/api/v1/automation/rules",
                Rule("x", "LEAD_CREATED", null, [new { type = forbidden, title = "x" }]))).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await author.Post("/api/v1/automation/rules", Rule("x", "LEAD_CREATED",
            new { op = "AND", items = new[] { new { field = "phone", @operator = "EQ", value = "0900000000" } } }, [NotifyUser("x")]))).ErrorCode);   // no PII field
        Assert.Equal("VALIDATION_ERROR", (await author.Post("/api/v1/automation/rules", Rule("x", "LEAD_CREATED",
            new { op = "AND", items = new object[] { new { op = "OR", items = new object[] { new { op = "AND", items = new[]
                { new { field = "status", @operator = "EQ", value = "NEW" } } } } } } }, [NotifyUser("x")]))).ErrorCode);                         // depth 3
        Assert.Equal("VALIDATION_ERROR", (await author.Post("/api/v1/automation/rules", Rule("x", "LEAD_CREATED",
            new { op = "AND", items = new[] { new { field = "source_channel", @operator = "GT", value = "FACEBOOK" } } }, [NotifyUser("x")]))).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await author.Post("/api/v1/automation/rules", Rule("x", "LEAD_CREATED", null,
            [new { type = "SEND_MESSAGE", channel = "SMS", smsText = "Chao ban" }]))).ErrorCode);                                         // lead has no customer
        Assert.Equal("VALIDATION_ERROR", (await author.Post("/api/v1/automation/rules", Rule("x", "LEAD_CREATED", null,
            [NotifyUser("Lead {full_name}")]))).ErrorCode);                                                                               // unknown placeholder

        // ------------------------------------------------------------------ rule A: LEAD_CREATED, FACEBOOK OR (has phone AND ZALO/WEBSITE), max 2 per hour
        var leadCreatedCondition = new
        {
            op = "OR",
            items = new object[]
            {
                new { field = "source_channel", @operator = "EQ", value = "FACEBOOK" },
                new { op = "AND", items = new object[]
                {
                    new { field = "has_phone", @operator = "EQ", value = true },
                    new { field = "source_channel", @operator = "IN", value = new[] { "ZALO", "WEBSITE" } },
                } },
            },
        };
        var ruleAReq = Rule("Lead mới cần gọi", "LEAD_CREATED", leadCreatedCondition,
        [
            new { type = "CREATE_TASK", assignee = "USER", userId = salesId, subject = "Gọi lead {lead_code}", content = "Nguồn {source_channel}", dueInHours = 4 },
            NotifyUser("Lead mới {lead_code}"),
        ], maxPerHour: 2);
        var ruleA = (await TenantScenario.Ok(author.Post("/api/v1/automation/rules", ruleAReq), Created)).Id;
        Assert.Equal("DRAFT", (await TenantScenario.Ok(author.Get($"/api/v1/automation/rules/{ruleA}"), Ok)).Data.GetProperty("status").GetString());
        var l0 = await TenantScenario.Ok(sales.Post("/api/v1/crm/leads", new { fullName = "Trước kích hoạt", phone = "0901 000 000", sourceChannel = "FACEBOOK" }), Created);
        await TenantScenario.Ok(author.Post($"/api/v1/automation/rules/{ruleA}/submit"), Ok);
        Assert.Equal("AUTOMATION_VERSION_SUBMITTED", (await author.Put($"/api/v1/automation/rules/{ruleA}", ruleAReq)).ErrorCode);
        Assert.Equal("FORBIDDEN", (await author.Post($"/api/v1/automation/rules/{ruleA}/activate")).ErrorCode);                      // author lacks activate
        Assert.Equal("STEP_UP_REQUIRED", (await activator.Post($"/api/v1/automation/rules/{ruleA}/activate")).ErrorCode);             // critical: step-up
        await activator.StepUp(TenantScenario.NewPassword);
        await activator2.StepUp(TenantScenario.NewPassword);
        await TenantScenario.Ok(activator.Post($"/api/v1/automation/rules/{ruleA}/activate"), Ok);

        // Four-eyes: whoever edited / submitted a version cannot activate it; a rejection needs a reason.
        var ruleX = (await TenantScenario.Ok(author.Post("/api/v1/automation/rules", Rule("Tự duyệt", "LEAD_CREATED", null, [NotifyUser("x")])), Created)).Id;
        await TenantScenario.Ok(activator.Put($"/api/v1/automation/rules/{ruleX}", Rule("Tự duyệt (sửa)", "LEAD_CREATED", null, [NotifyUser("y")])), Ok);
        Assert.Equal("INVALID_TRANSITION", (await activator2.Post($"/api/v1/automation/rules/{ruleX}/activate")).ErrorCode);       // not submitted
        await TenantScenario.Ok(author.Post($"/api/v1/automation/rules/{ruleX}/submit"), Ok);
        Assert.Equal("SOD_VIOLATION", (await activator.Post($"/api/v1/automation/rules/{ruleX}/activate")).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await activator2.Post($"/api/v1/automation/rules/{ruleX}/reject", new { reason = "" })).ErrorCode);
        var rejected = await TenantScenario.Ok(activator2.Post($"/api/v1/automation/rules/{ruleX}/reject", new { reason = "Trùng quy tắc A" }), Ok);
        Assert.Equal("REJECTED", rejected.Data.GetProperty("versions")[0].GetProperty("status").GetString());
        Assert.Equal("DRAFT", rejected.Data.GetProperty("status").GetString());
        Assert.Equal("AUTOMATION_SCOPE_FIXED", (await author.Put($"/api/v1/automation/rules/{ruleX}",
            new { legalEntityId = le, projectId = 999999, name = "x", triggerCode = "LEAD_CREATED", actions = new[] { NotifyUser("x") } })).ErrorCode);

        // More rules (one per trigger type exercised here).
        var ruleB = await ActivateNewAsync(author, activator, Rule("Báo người được giao lead", "LEAD_ASSIGNED", null,
            [new { type = "NOTIFY", recipient = "OWNER", title = "Bạn được giao lead {lead_code}" }]));
        var ruleC = await ActivateNewAsync(author, activator, Rule("Nhắc 1 giờ sau khi liên hệ", "LEAD_STATUS_CHANGED",
            new { op = "AND", items = new[] { new { field = "status", @operator = "EQ", value = "CONTACTING" } } }, [NotifyUser("Theo dõi lead {lead_code}", 60)]));
        var ruleD = await ActivateNewAsync(author, activator2, Rule("Cảm ơn khách mới", "LEAD_CONVERTED", null,
        [
            new { type = "SEND_MESSAGE", channel = "SMS", purpose = "SERVICE", smsText = "LandCore cam on {customer_name} (ma {lead_code})" },
            new { type = "SEND_MESSAGE", channel = "SMS", purpose = "MARKETING", smsText = "Uu dai thang nay cho {customer_name}" },
        ]));
        var ruleE = await ActivateNewAsync(author, activator, Rule("Yêu cầu gấp", "TICKET_CREATED",
            new { op = "AND", items = new[] { new { field = "priority", @operator = "IN", value = new[] { "HIGH", "URGENT" } } } },
        [
            new { type = "NOTIFY", recipient = "OWNER", title = "Yêu cầu gấp {ticket_no}", body = "Loại {category}" },
            new { type = "CREATE_TASK", assignee = "OWNER", subject = "Gọi lại khách về {ticket_no}" },
        ]));
        var ruleF = await ActivateNewAsync(author, activator2, Rule("Sắp quá hạn yêu cầu", "TICKET_SLA_NEAR_BREACH", null,
            [new { type = "CREATE_TASK", assignee = "OWNER", subject = "Xử lý gấp {ticket_no} trước {resolution_due_time}" }], offset: 4));
        var ruleG = await ActivateNewAsync(author, activator, Rule("Lead quá hạn liên hệ", "LEAD_FIRST_CONTACT_OVERDUE", null,
            [NotifyUser("Lead {lead_code} quá hạn liên hệ lần đầu")], offset: 0));

        // ------------------------------------------------------------------ events
        async Task<ApiUser.Result> LeadAsync(string name, string channel, string? phone, string? email = null) =>
            await TenantScenario.Ok(sales.Post("/api/v1/crm/leads", new { fullName = name, phone, email, sourceChannel = channel }), Created);
        var l1 = await LeadAsync("Lead Facebook", "FACEBOOK", "0901 111 111");
        var l2 = await LeadAsync("Lead vãng lai", "WALK_IN", null, "vanglai@example.vn");
        var l3 = await LeadAsync("Lead Zalo", "ZALO", "0901 333 333");
        var l4 = await LeadAsync("Lead Website", "WEBSITE", "0901 444 444");
        var s1 = await RunEngineAsync(tenantId);
        Assert.True(s1.Events >= 4, s1.ToString());
        var ex = await ExecutionsAsync(tenantId);
        List<Exec> Of(long rule, ApiUser.Result lead) => ex.Where(e => e.RuleId == rule && e.EntityId == lead.Id).ToList();
        Assert.Empty(ex.Where(e => e.EntityId == l0.Id));                                                                   // before activation
        Assert.Equal([("CREATE_TASK", "DONE"), ("NOTIFY", "DONE")], Of(ruleA, l1).Select(e => (e.ActionType, e.Status)));
        Assert.Equal("SKIPPED_CONDITION", Assert.Single(Of(ruleA, l2)).Status);                                               // WALK_IN, no phone
        Assert.Equal([("CREATE_TASK", "DONE"), ("NOTIFY", "DONE")], Of(ruleA, l3).Select(e => (e.ActionType, e.Status)));    // nested AND
        Assert.Equal("SKIPPED_RATE_LIMIT", Assert.Single(Of(ruleA, l4)).Status);                                             // 3rd start in the hour
        var taskRef = Of(ruleA, l1)[0].ResultRef!;
        Assert.StartsWith("crm.Activity:", taskRef);
        await using (var sys = await SystemAsync())
        {
            var task = await sys.QuerySingleAsync<(string Subject, string Source, long OwnerUserId, string ActivityType)>(
                "SELECT Subject, Source, OwnerUserId, ActivityType FROM crm.Activity WHERE Id = @id", new { id = long.Parse(taskRef.Split(':')[1]) });
            Assert.Equal(($"Gọi lead {l1.Data.GetProperty("leadCode").GetString()}", "SYSTEM", salesId, "TASK"), task);
            var notes = (await sys.QueryAsync<string>("SELECT Title FROM core.Notification WHERE UserId = @salesId AND Category = 'AUTOMATION'", new { salesId })).ToList();
            Assert.Contains($"Lead mới {l1.Data.GetProperty("leadCode").GetString()}", notes);
            Assert.DoesNotContain(notes, n => n.Contains("Lead Facebook"));                                                // no personal data in texts
        }

        // Idempotent: a second run, and even a redelivered event, act once per (version, event, target).
        var count = ex.Count;
        await RunEngineAsync(tenantId);
        await using (var sys = await SystemAsync())
            await sys.ExecuteAsync("""
                DELETE i FROM core.InboxMessage i JOIN core.OutboxMessage o ON o.EventId = i.EventId
                WHERE i.Handler = 'automation-engine' AND o.TenantId = @tenantId AND o.EventType = 'Lead.Created';
                """, new { tenantId });
        await RunEngineAsync(tenantId);
        Assert.Equal(count, (await ExecutionsAsync(tenantId)).Count);

        // Loop protection: an event caused by this rule's own action (depth 1) or a chain of depth 2 is not acted on.
        await using (var sys = await SystemAsync())
        {
            foreach (var corr in new[] { $"aut:{ruleA}:1", $"aut:{ruleB}:2" })
                await sys.ExecuteAsync("""
                    INSERT core.OutboxMessage (TenantId, EventId, EventType, EventVersion, LegalEntityId, PayloadJson, CorrelationId, OccurredAt)
                    SELECT TOP (1) TenantId, NEWID(), EventType, EventVersion, LegalEntityId, PayloadJson, @corr, SYSUTCDATETIME()
                    FROM core.OutboxMessage WHERE TenantId = @tenantId AND EventType = 'Lead.Created' AND PayloadJson LIKE '%' + @code + '%';
                    """, new { tenantId, corr, code = l1.Data.GetProperty("leadCode").GetString() });
        }
        await RunEngineAsync(tenantId);
        ex = await ExecutionsAsync(tenantId);
        Assert.Equal(2, Of(ruleA, l1).Count(e => e.Status == "SKIPPED_LOOP"));
        Assert.Equal(2, Of(ruleA, l1).Count(e => e.Status == "DONE"));

        // ------------------------------------------------------------------ LEAD_ASSIGNED → owner notified
        var assigned = await TenantScenario.Ok(sales.Post($"/api/v1/crm/leads/{l3.Id}/assign", new { assignedUserId = salesId, rowVersion = Rv(l3) }), Ok);
        // ------------------------------------------------------------------ LEAD_STATUS_CHANGED with a 60-minute delay re-checked at run time
        async Task<ApiUser.Result> ContactAsync(ApiUser.Result lead)
        {
            await TenantScenario.Ok(sales.Post("/api/v1/crm/activities", new { leadId = lead.Id, activityType = "CALL", subject = "Gọi lần đầu", done = true }), Created);
            return await TenantScenario.Ok(sales.Get($"/api/v1/crm/leads/{lead.Id}"), Ok);
        }
        var c3 = await ContactAsync(assigned);                       // stays CONTACTING → delayed notification is sent
        var c4 = await ContactAsync(l4);                             // becomes LOST before the delay is over → skipped
        var c1 = await ContactAsync(l1);
        await RunEngineAsync(tenantId);
        ex = await ExecutionsAsync(tenantId);
        Assert.Equal(("NOTIFY", "DONE"), Of(ruleB, l3).Select(e => (e.ActionType, e.Status)).Single());
        var pendingC = ex.Where(e => e.RuleId == ruleC && e.Status == "PENDING").ToList();
        Assert.Equal(new[] { l3.Id, l4.Id, l1.Id }.Order(), pendingC.Select(e => e.EntityId).Order());
        await TenantScenario.Ok(sales.Post($"/api/v1/crm/leads/{l4.Id}/status", new { status = "LOST", reason = "Không nghe máy", lostReasonCode = "UNREACHABLE", rowVersion = Rv(c4) }), Ok);
        await RunEngineAsync(tenantId);                                              // the LOST change itself does not match "status = CONTACTING"
        await BackdateAsync(tenantId, le, pendingC.Where(e => e.EntityId != l1.Id).Select(e => e.Id));
        await RunEngineAsync(tenantId);
        ex = await ExecutionsAsync(tenantId);
        Assert.Equal("DONE", ex.Single(e => e.Id == pendingC.Single(p => p.EntityId == l3.Id).Id).Status);
        var reChecked = ex.Single(e => e.Id == pendingC.Single(p => p.EntityId == l4.Id).Id);
        Assert.Equal("SKIPPED_CONDITION", reChecked.Status);
        Assert.Contains("khi đến giờ chạy", reChecked.Reason);

        // ------------------------------------------------------------------ LEAD_CONVERTED → SMS: service with consent sent, marketing blocked
        var q1 = await TenantScenario.Ok(sales.Post($"/api/v1/crm/leads/{l1.Id}/status", new { status = "QUALIFIED", rowVersion = Rv(c1) }), Ok);
        var converted = await TenantScenario.Ok(sales.Post($"/api/v1/crm/leads/{l1.Id}/convert", new
        {
            customer = new { customerType = "INDIVIDUAL", consents = new[] { Consent("CONTRACT") } }, rowVersion = Rv(q1),
        }), Ok);
        var customerId = converted.Data.GetProperty("customerId").GetInt64();
        await RunEngineAsync(tenantId);
        ex = await ExecutionsAsync(tenantId);
        var d = Of(ruleD, l1);
        Assert.Equal(2, d.Count);
        var quiet = AutomationEngine.OutsideQuietHours(DateTime.UtcNow) > DateTime.UtcNow.AddMinutes(1);
        if (!quiet)
        {
            Assert.Equal("DONE", d[0].Status);
            Assert.Contains(Api.Providers.Calls, c => c.Url.Contains("esms.vn") && c.Body.Contains("LandCore cam on Lead Facebook"));
            Assert.Equal(("SKIPPED_CONSENT", "CRM_CONSENT_REQUIRED"), (d[1].Status, d[1].Reason));                       // no MARKETING consent
            Assert.DoesNotContain(Api.Providers.Calls, c => c.Body.Contains("Uu dai thang nay"));
        }
        else Assert.All(d, e => Assert.Equal("PENDING", e.Status));                                                       // 21:00–07:00: waits for 07:00
        // The pending reminder of l1 is re-checked: the lead is CONVERTED now.
        await BackdateAsync(tenantId, le, pendingC.Where(e => e.EntityId == l1.Id).Select(e => e.Id));
        await RunEngineAsync(tenantId);
        Assert.Equal("SKIPPED_CONDITION", (await ExecutionsAsync(tenantId)).Single(e => e.Id == pendingC.Single(p => p.EntityId == l1.Id).Id).Status);

        // ------------------------------------------------------------------ pause cancels waiting actions; resume needs the activate permission
        var l5 = await LeadAsync("Lead tạm dừng", "HOTLINE", "0901 555 555");
        await ContactAsync(l5);
        await RunEngineAsync(tenantId);
        var waiting = (await ExecutionsAsync(tenantId)).Single(e => e.RuleId == ruleC && e.EntityId == l5.Id);
        Assert.Equal("PENDING", waiting.Status);
        Assert.Equal("PAUSED", (await TenantScenario.Ok(author.Post($"/api/v1/automation/rules/{ruleC}/pause"), Ok)).Data.GetProperty("status").GetString());
        await BackdateAsync(tenantId, le, [waiting.Id]);
        await RunEngineAsync(tenantId);
        Assert.Equal("CANCELLED", (await ExecutionsAsync(tenantId)).Single(e => e.Id == waiting.Id).Status);
        Assert.Equal("FORBIDDEN", (await author.Post($"/api/v1/automation/rules/{ruleC}/resume")).ErrorCode);
        Assert.Equal("ACTIVE", (await TenantScenario.Ok(activator.Post($"/api/v1/automation/rules/{ruleC}/resume"), Ok)).Data.GetProperty("status").GetString());

        // ------------------------------------------------------------------ LEAD_FIRST_CONTACT_OVERDUE (schedule)
        await db.AsTenantAdminAsync(tenantId, [le], c => c.ExecuteAsync(
            "UPDATE crm.Lead SET FirstContactDueAt = DATEADD(MINUTE, -10, SYSUTCDATETIME()) WHERE Id = @Id;", new { l2.Id }));
        await RunEngineAsync(tenantId);
        await RunEngineAsync(tenantId);
        Assert.Equal("DONE", Assert.Single((await ExecutionsAsync(tenantId)).Where(e => e.RuleId == ruleG && e.EntityId == l2.Id)).Status);   // once

        // ------------------------------------------------------------------ tickets: TICKET_CREATED with condition, TICKET_SLA_NEAR_BREACH (schedule)
        var customer = await TenantScenario.Ok(sales.Post("/api/v1/crm/customers", new
        {
            customerType = "INDIVIDUAL", fullName = "Khách Yêu Cầu", nationalityCode = "VN",
            contactPoints = new object[] { new { channel = "PHONE", value = "0902 777 888", isPrimary = true } }, consents = new[] { Consent("CONTRACT") },
        }), Created);
        async Task<ApiUser.Result> TicketAsync(string priority) => await TenantScenario.Ok(sales.Post("/api/v1/cs/tickets", new
        {
            legalEntityId = le, customerId = customer.Id, category = "PAYMENT", priority, channel = "HOTLINE", subject = "Hỏi tiến độ thanh toán",
            description = "Khách hỏi lịch thanh toán", assignedUserId = salesId,
        }), Created);
        var urgent = await TicketAsync("URGENT");
        var normal = await TicketAsync("NORMAL");
        await db.AsTenantAdminAsync(tenantId, [le], c => c.ExecuteAsync(
            "UPDATE cs.Ticket SET ResolutionDueAt = DATEADD(HOUR, 2, SYSUTCDATETIME()) WHERE Id = @Id;", new { normal.Id }));
        await RunEngineAsync(tenantId);
        await RunEngineAsync(tenantId);
        ex = await ExecutionsAsync(tenantId);
        Assert.Equal([("NOTIFY", "DONE"), ("CREATE_TASK", "DONE")], Of(ruleE, urgent).Select(e => (e.ActionType, e.Status)));
        Assert.Equal("SKIPPED_CONDITION", Assert.Single(Of(ruleE, normal)).Status);
        var sla = Assert.Single(Of(ruleF, normal));
        Assert.Equal("DONE", sla.Status);
        await using (var sys = await SystemAsync())
        {
            var task = await sys.QuerySingleAsync<(long? CustomerId, long OwnerUserId)>("SELECT CustomerId, OwnerUserId FROM crm.Activity WHERE Id = @id",
                new { id = long.Parse(sla.ResultRef!.Split(':')[1]) });
            Assert.Equal((customer.Id, salesId), task);
        }

        // ------------------------------------------------------------------ views: list, detail, execution log, dry-run without side effects
        var list = await TenantScenario.Ok(author.Get("/api/v1/automation/rules"), Ok);
        Assert.Contains(list.Data.EnumerateArray(), r => r.GetProperty("id").GetInt64() == ruleA && r.GetProperty("done24h").GetInt32() >= 4);
        var log = await TenantScenario.Ok(author.Get($"/api/v1/automation/executions?ruleId={ruleA}"), Ok);
        Assert.Contains(log.Data.EnumerateArray(), e => e.GetProperty("status").GetString() == "SKIPPED_RATE_LIMIT");
        var before = (await ExecutionsAsync(tenantId)).Count;
        var dry = await TenantScenario.Ok(author.Post($"/api/v1/automation/rules/{ruleA}/dry-run?days=1"), Ok);
        Assert.True(dry.Data.GetProperty("scanned").GetInt32() >= 5, dry.ToString());
        var items = dry.Data.GetProperty("items").EnumerateArray().ToList();
        Assert.Contains(items, i => i.GetProperty("entityId").GetInt64() == l3.Id && i.GetProperty("matched").GetBoolean());
        Assert.Contains(items, i => i.GetProperty("entityId").GetInt64() == l2.Id && i.GetProperty("reason").GetString() == "CONDITION");
        Assert.DoesNotContain("Lead Facebook", dry.Body.GetRawText());
        Assert.Equal(before, (await ExecutionsAsync(tenantId)).Count);
        // An edit of an active rule is a new draft version; the active one keeps running until the new one is activated.
        var edited = await TenantScenario.Ok(author.Put($"/api/v1/automation/rules/{ruleA}", ruleAReq), Ok);
        Assert.Equal(("ACTIVE", 2), (edited.Data.GetProperty("status").GetString(), edited.Data.GetProperty("versions").GetArrayLength()));

        // ------------------------------------------------------------------ tenant isolation
        var t2 = await TenantScenario.CreateAsync(db, Api);
        var viewer2Role = await RoleAsync(t2, "AUTO_VIEW", "automation.rule.view");
        var (viewer2, _) = await UserWithRoleAsync(t2, "viewer2", viewer2Role, t2.LegalEntityId);
        Assert.Equal(HttpStatusCode.NotFound, (await viewer2.Get($"/api/v1/automation/rules/{ruleA}")).Status);
        Assert.Empty((await TenantScenario.Ok(viewer2.Get("/api/v1/automation/rules"), Ok)).Data.EnumerateArray());
        Assert.Empty((await TenantScenario.Ok(viewer2.Get($"/api/v1/automation/executions?ruleId={ruleA}"), Ok)).Data.EnumerateArray());
        var tenant2 = await TenantIdAsync(t2);
        await RunEngineAsync(tenant2);
        Assert.Empty(await ExecutionsAsync(tenant2));

        // Everything is audited.
        await using (var sys = await SystemAsync())
        {
            var actions = (await sys.QueryAsync<string>("""
                SELECT DISTINCT a.Action FROM core.AuditLog a WHERE a.TenantId = @tenantId AND a.EntityName = 'core.AutomationRule'
                """, new { tenantId })).ToHashSet();
            foreach (var a in new[] { "CREATE", "UPDATE", "SUBMIT", "ACTIVATE", "REJECT", "PAUSE", "RESUME", "DRY_RUN" }) Assert.Contains(a, actions);
        }
    }

    [SkippableFact]
    public async Task Opportunity_stage_changed_trigger_notifies_and_creates_a_follow_up_task_when_an_opportunity_is_lost()
    {
        Skip.IfNot(db.Available, Skip_);
        var t = await TenantScenario.CreateAsync(db, Api);
        var tenantId = await TenantIdAsync(t);
        var le = t.LegalEntityId;
        var salesRole = await RoleAsync(t, "SALES", "prj.project.view", "prj.project.create", "crm.customer.view", "crm.customer.create", "crm.consent.view",
            "crm.lead.view", "crm.lead.create", "crm.lead.update", "crm.lead.convert", "crm.opportunity.view", "crm.opportunity.manage", "crm.activity.view",
            "crm.activity.manage");
        var authorRole = await RoleAsync(t, "AUTO_AUTHOR", "automation.rule.view", "automation.rule.manage");
        var activatorRole = await RoleAsync(t, "AUTO_ACTIVATOR", "automation.rule.view", "automation.rule.manage", "automation.rule.activate");
        await TenantScenario.Ok(t.Admin.Post("/api/v1/wf/definitions", new { workflowCode = "RULE_CRM", workflowName = "Duyệt quy tắc CRM",
            documentType = "BUSINESS_RULE", variant = "CRM", priority = 0,
            steps = new[] { new { stepNo = 1, stepName = "DPO", approvalMode = "ANY", approverType = "ROLE", approverRoleId = t.ApproverRoleId } } }), Created);
        var (sales, salesId) = await UserWithRoleAsync(t, "oppsales", salesRole, le);
        var (author, _) = await UserWithRoleAsync(t, "oppauthor", authorRole, le);
        var (activator, _) = await UserWithRoleAsync(t, "oppactivator", activatorRole, le);
        await activator.StepUp(TenantScenario.NewPassword);
        var maker = await t.SignInAsync(Api, "maker");
        var approver = await t.SignInAsync(Api, "approver");
        await approver.StepUp(TenantScenario.NewPassword);
        await ApproveRuleAsync(maker, approver, le, "CRM_CONSENT_PURPOSES", new { policyVersion = "2026.1", purposes = new object[]
        {
            new { code = "CONTRACT", name = "Giao kết và thực hiện hợp đồng", requiredFor = new[] { "CUSTOMER_CREATE", "LEAD_CONVERT" } },
        } });

        // ------------------------------------------------------------------ catalogue: typed fields, codes / ids only
        var catalog = await TenantScenario.Ok(author.Get("/api/v1/automation/catalog"), Ok);
        var trigger = catalog.Data.GetProperty("triggers").EnumerateArray().Single(x => x.GetProperty("code").GetString() == "OPPORTUNITY_STAGE_CHANGED");
        Assert.Equal("Opportunity.StageChanged", trigger.GetProperty("eventType").GetString());
        var fields = trigger.GetProperty("fields").EnumerateArray().Select(f => f.GetProperty("key").GetString()!).ToHashSet();
        foreach (var f in new[] { "stage", "previous_stage", "lost_reason_code", "project_id", "owner_user_id" }) Assert.Contains(f, fields);
        Assert.DoesNotContain("close_note", fields);
        Assert.DoesNotContain("customer_name", fields);

        object Rule(string name, object? condition, object[] actions) => new { legalEntityId = le, name, triggerCode = "OPPORTUNITY_STAGE_CHANGED", condition, actions };
        Assert.Equal("VALIDATION_ERROR", (await author.Post("/api/v1/automation/rules", Rule("x",
            new { op = "AND", items = new[] { new { field = "close_note", @operator = "EQ", value = "x" } } },
            [new { type = "NOTIFY", recipient = "OWNER", title = "x" }]))).ErrorCode);
        var lostRule = await ActivateNewAsync(author, activator, Rule("Cơ hội thua cần xem lại",
            new { op = "AND", items = new[] { new { field = "stage", @operator = "EQ", value = "LOST" } } },
        [
            new { type = "NOTIFY", recipient = "OWNER", title = "Cơ hội {opportunity_code} thua ({lost_reason_code})" },
            new { type = "CREATE_TASK", assignee = "OWNER", subject = "Xem lại cơ hội {opportunity_code} – lý do {lost_reason_code}", dueInHours = 24 },
        ]));

        // ------------------------------------------------------------------ two opportunities: one lost, one won
        var project = (await TenantScenario.Ok(sales.Post("/api/v1/prj/projects", new { projectCode = "OPPAUT", projectName = "Dự án OPPAUT",
            projectType = "RESIDENTIAL_APARTMENT", provinceCode = "79" }), Created)).Id;
        async Task<(long Id, string Code, string RowVersion)> OpportunityAsync(string name, string phone)
        {
            var lead = await TenantScenario.Ok(sales.Post("/api/v1/crm/leads", new { projectId = project, fullName = name, phone, sourceChannel = "WEBSITE" }), Created);
            await TenantScenario.Ok(sales.Post("/api/v1/crm/activities", new { leadId = lead.Id, activityType = "CALL", subject = "Gọi lần đầu", done = true }), Created);
            var contacting = await TenantScenario.Ok(sales.Get($"/api/v1/crm/leads/{lead.Id}"), Ok);
            var qualified = await TenantScenario.Ok(sales.Post($"/api/v1/crm/leads/{lead.Id}/status", new { status = "QUALIFIED", rowVersion = Rv(contacting) }), Ok);
            var converted = await TenantScenario.Ok(sales.Post($"/api/v1/crm/leads/{lead.Id}/convert", new
            {
                customer = new { customerType = "INDIVIDUAL", consents = new[] { Consent("CONTRACT") } }, rowVersion = Rv(qualified),
            }), Ok);
            var customerId = converted.Data.GetProperty("customerId").GetInt64();
            var opp = (await TenantScenario.Ok(sales.Get($"/api/v1/crm/opportunities?customerId={customerId}"), Ok)).Data[0];
            return (opp.GetProperty("id").GetInt64(), opp.GetProperty("opportunityCode").GetString()!, opp.GetProperty("rowVersion").GetString()!);
        }
        var lostOpp = await OpportunityAsync("Khách Trần Văn Mất", "0902 111 222");
        var wonOpp = await OpportunityAsync("Khách Lê Thị Thắng", "0902 333 444");
        await TenantScenario.Ok(sales.Post($"/api/v1/crm/opportunities/{lostOpp.Id}/close-lost",
            new { lostReasonCode = "PRICE", note = "Khách Trần Văn Mất chê giá", rowVersion = lostOpp.RowVersion }), Ok);
        await DealSeed.DepositedForOpportunityAsync(db, t.Code, t.LegalEntityId, wonOpp.Id);   // ADR-096: won needs a deposited deal
        await TenantScenario.Ok(sales.Post($"/api/v1/crm/opportunities/{wonOpp.Id}/close-won", new { rowVersion = wonOpp.RowVersion }), Ok);

        await RunEngineAsync(tenantId);
        var ex = (await ExecutionsAsync(tenantId)).Where(e => e.RuleId == lostRule).ToList();
        Assert.All(ex, e => Assert.Equal("crm.Opportunity", e.EntityType));
        Assert.Equal([("NOTIFY", "DONE"), ("CREATE_TASK", "DONE")],
            ex.Where(e => e.EntityId == lostOpp.Id).OrderBy(e => e.ActionNo).Select(e => (e.ActionType, e.Status)));
        Assert.Equal("SKIPPED_CONDITION", Assert.Single(ex.Where(e => e.EntityId == wonOpp.Id)).Status);
        var taskRef = ex.Single(e => e.EntityId == lostOpp.Id && e.ActionType == "CREATE_TASK").ResultRef!;
        Assert.StartsWith("crm.Activity:", taskRef);
        await using (var sys = await SystemAsync())
        {
            var notes = (await sys.QueryAsync<(string Title, string EntityType, long EntityId)>(
                "SELECT Title, EntityType, EntityId FROM core.Notification WHERE UserId = @salesId AND Category = 'AUTOMATION'", new { salesId })).ToList();
            Assert.Equal(($"Cơ hội {lostOpp.Code} thua (PRICE)", "crm.Opportunity", lostOpp.Id), Assert.Single(notes));
            var task = await sys.QuerySingleAsync<(string Subject, string Source, long OwnerUserId, string ActivityType, long? CustomerId)>(
                "SELECT Subject, Source, OwnerUserId, ActivityType, CustomerId FROM crm.Activity WHERE Id = @id", new { id = long.Parse(taskRef.Split(':')[1]) });
            Assert.Equal(($"Xem lại cơ hội {lostOpp.Code} – lý do PRICE", "SYSTEM", salesId, "TASK"), (task.Subject, task.Source, task.OwnerUserId, task.ActivityType));
            Assert.NotNull(task.CustomerId);
            // no personal data or free-text note in the stored fact
            var facts = string.Join("\n", await sys.QueryAsync<string>("SELECT FactJson FROM core.AutomationExecution WHERE TenantId = @tenantId", new { tenantId }));
            Assert.DoesNotContain("Trần Văn Mất", facts);
            Assert.DoesNotContain("chê giá", facts);
            Assert.Contains("\"previous_stage\":\"NEW\"", facts);
        }

        // Idempotent: a second run acts once per (version, event, target).
        var count = (await ExecutionsAsync(tenantId)).Count;
        await RunEngineAsync(tenantId);
        Assert.Equal(count, (await ExecutionsAsync(tenantId)).Count);
    }

    private async Task<SqlConnection> SystemAsync()
    {
        var sys = new SqlConnection(db.SystemConnectionString);
        await sys.OpenAsync();
        await sys.ExecuteAsync($"EXEC {SqlCompat.SetSessionContextProcedure} N'IsSystem', 1");
        return sys;
    }
}
