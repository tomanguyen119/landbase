using Dapper;
using LandBase.Modules.Contract.Contracts;
using LandBase.Modules.Crm;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.Platform.Integration;
using LandBase.Platform.Jobs;
using LandBase.Platform.Rules;
using LandBase.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace LandBase.IntegrationTests;

/// <summary>
/// LD-006 (customer protection by CRM_PROTECTION_POLICY, checked by Sales when a hold is placed) and LD-007 (b) (an opportunity is WON when the sale
/// contract of its deal is signed – never on a hold or a deposit), end to end through the API, the database and the outbox dispatcher.
/// </summary>
public sealed partial class SalesTests
{
    private static object ProtectedCustomer(string name, string idNo, string phone) => new
    {
        customerType = "INDIVIDUAL", fullName = name, dateOfBirth = "1988-01-02", nationalityCode = "VN",
        identities = new[] { new { idType = "CCCD", idNumber = idNo, issuedDate = "2021-05-01", issuedPlace = "Cục CS QLHC về TTXH", isPrimary = true } },
        contactPoints = new[] { new { channel = "PHONE", value = phone, isPrimary = true } },
        consents = new[] { new { purposeCode = "CONTRACT", policyVersion = "2026.1", granted = true, channel = "PAPER" } },
    };

    private Task<List<(long Id, string ProtectionScope, long? OwnerUserId, string Source, string Status, string? EndReason, DateTime ToAt)>> ProtectionsAsync(
        long tenantId, long customerId) =>
        db.AsTenantAdminAsync(tenantId, [], async c => (await c.QueryAsync<(long, string, long?, string, string, string?, DateTime)>("""
            SELECT Id, ProtectionScope, OwnerUserId, Source, Status, EndReason, ToAt FROM crm.CustomerProtection WHERE CustomerId = @customerId ORDER BY Id;
            """, new { customerId })).ToList());

    private async Task HoldPolicyAsync(Arranged a) =>
        await ApproveRuleAsync(a.Maker, a.Approver, a.T, "SAL_HOLD_POLICY", new { durationHours = 24, maxActivePerSale = 5, allowMoney = false,
            queueEnabled = false, extensionHours = 12, maxExtensions = 1 });

    [SkippableFact]
    public async Task LD006_without_a_policy_or_with_scope_NONE_nothing_is_protected_and_any_seller_holds()
    {
        Skip.IfNot(db.Available, Skip_);
        var a = await ArrangeAsync(3);
        await HoldPolicyAsync(a);
        var role = await RoleAsync(a.T, "SELLER_LD006", SellerPermissions);
        var (s1, _) = await SellerAsync(a.T, "ld6s1", role);
        var (s2, _) = await SellerAsync(a.T, "ld6s2", role);

        // No CRM_PROTECTION_POLICY: a customer registered by s1 has no protection row, another seller holds for it (behaviour before LD-006).
        var c1 = (await TenantScenario.Ok(s1.Post("/api/v1/crm/customers", ProtectedCustomer("Lê Văn Một", "079088000601", "0913000601")), Created)).Id;
        Assert.Empty(await ProtectionsAsync(a.TenantId, c1));
        await TenantScenario.Ok(s2.Post("/api/v1/sal/holds", new { propertyId = a.Units[0], customerId = c1 }), Created);

        // Scope NONE approved explicitly: the same – nothing is written, nobody is refused.
        await ApproveRuleAsync(a.Maker, a.Approver, a.T, "CRM_PROTECTION_POLICY", new { scope = "NONE", protectionDays = 30, extendOnActivity = false });
        var c2 = (await TenantScenario.Ok(s1.Post("/api/v1/crm/customers", ProtectedCustomer("Lê Văn Hai", "079088000602", "0913000602")), Created)).Id;
        Assert.Empty(await ProtectionsAsync(a.TenantId, c2));
        await TenantScenario.Ok(s2.Post("/api/v1/sal/holds", new { propertyId = a.Units[1], customerId = c2 }), Created);
        // The schema of the rule is enforced on entry (protectionDays 1–365).
        var bad = await a.Maker.Post("/api/v1/core/rules/versions", new { ruleCode = "CRM_PROTECTION_POLICY", scopeLegalEntityId = a.T.LegalEntityId,
            value = new { scope = "SALE", protectionDays = 0, extendOnActivity = false }, legalReference = "test", effectiveFrom = Today });
        Assert.NotEqual(Created, bad.Status);
    }

    [SkippableFact]
    public async Task LD006_scope_SALE_blocks_another_seller_until_a_reassign_moves_it_and_ends_when_it_expires()
    {
        Skip.IfNot(db.Available, Skip_);
        var a = await ArrangeAsync(4);
        await HoldPolicyAsync(a);
        await ApproveRuleAsync(a.Maker, a.Approver, a.T, "CRM_PROTECTION_POLICY", new { scope = "SALE", protectionDays = 30, extendOnActivity = true });
        var role = await RoleAsync(a.T, "SELLER_LD006", SellerPermissions);
        var (s1, s1Id) = await SellerAsync(a.T, "ld6owner", role);
        var (s2, s2Id) = await SellerAsync(a.T, "ld6rival", role);
        var (lead, _) = await SellerAsync(a.T, "ld6lead", await RoleAsync(a.T, "TEAM_LEAD_LD006", "crm.customer.view", "crm.customer.reassign"));
        const string name = "Phạm Thị Bảo Vệ";

        // Registered by s1 → protected for s1 for protectionDays.
        var c = (await TenantScenario.Ok(s1.Post("/api/v1/crm/customers", ProtectedCustomer(name, "079088000701", "0913000701")), Created)).Id;
        var p = Assert.Single(await ProtectionsAsync(a.TenantId, c));
        Assert.Equal(("SALE", s1Id, "REGISTER", "ACTIVE"), (p.ProtectionScope, p.OwnerUserId, p.Source, p.Status));
        Assert.InRange(p.ToAt, DateTime.UtcNow.AddDays(29), DateTime.UtcNow.AddDays(31));

        // Another seller is refused with CUSTOMER_PROTECTED – and the answer names nobody (no customer or owner data).
        var refused = await s2.Post("/api/v1/sal/holds", new { propertyId = a.Units[0], customerId = c });
        Assert.Equal("CUSTOMER_PROTECTED", refused.ErrorCode);
        var body = refused.Body.ToString();
        Assert.DoesNotContain(name, body);
        Assert.DoesNotContain("0913000701", body);
        Assert.DoesNotContain("ld6owner", body);
        // The protected seller holds.
        await TenantScenario.Ok(s1.Post("/api/v1/sal/holds", new { propertyId = a.Units[0], customerId = c }), Created);

        // Transfer through crm.customer.reassign: the protection of s1 ends, a new one starts for s2.
        var now = await TenantScenario.Ok(lead.Get($"/api/v1/crm/customers/{c}"), Ok);
        await TenantScenario.Ok(lead.Post($"/api/v1/crm/customers/{c}/owner", new { ownerUserId = s2Id, reason = "Khách đề nghị đổi người chăm sóc",
            rowVersion = Rv(now) }), Ok);
        var rows = await ProtectionsAsync(a.TenantId, c);
        Assert.Equal(2, rows.Count);
        Assert.Equal("ENDED", rows[0].Status);
        Assert.StartsWith("REASSIGN", rows[0].EndReason);
        Assert.Equal(("SALE", s2Id, "REASSIGN", "ACTIVE"), (rows[1].ProtectionScope, rows[1].OwnerUserId, rows[1].Source, rows[1].Status));
        await TenantScenario.Ok(s2.Post("/api/v1/sal/holds", new { propertyId = a.Units[1], customerId = c }), Created);
        Assert.Equal("CUSTOMER_PROTECTED", (await s1.Post("/api/v1/sal/holds", new { propertyId = a.Units[2], customerId = c })).ErrorCode);

        // Expiry is by time: once ToAt has passed, anybody may hold again (no job needed).
        await db.AsTenantAdminAsync(a.TenantId, [], conn => conn.ExecuteAsync(
            "UPDATE crm.CustomerProtection SET FromAt = DATEADD(day, -40, FromAt), ToAt = DATEADD(minute, -1, SYSUTCDATETIME()) WHERE Id = @Id", new { rows[1].Id }));
        await TenantScenario.Ok(s1.Post("/api/v1/sal/holds", new { propertyId = a.Units[2], customerId = c }), Created);

        // The rows are evidence: the runtime login cannot delete them nor change who they protected.
        await using var rt = new SqlConnection(db.RuntimeConnectionString);
        await rt.OpenAsync();
        await rt.ExecuteAsync($"EXEC {SqlCompat.SetSessionContextProcedure} N'TenantId', @t;", new { t = a.TenantId });
        Assert.Equal(229, (await Assert.ThrowsAsync<SqlException>(() => rt.ExecuteAsync("DELETE FROM crm.CustomerProtection WHERE CustomerId = @c", new { c }))).Number);
        Assert.Equal(230, (await Assert.ThrowsAsync<SqlException>(() =>
            rt.ExecuteAsync("UPDATE crm.CustomerProtection SET OwnerUserId = @s1Id WHERE CustomerId = @c", new { s1Id, c }))).Number);
    }

    // ------------------------------------------------------------------------------------------------------------------ LD-007 (b)

    /// <summary>The Worker as deployed for CRM: outbox dispatcher + the CRM subscribers (system login, system data context per tenant).</summary>
    private ServiceProvider CrmWorker()
    {
        var s = new ServiceCollection();
        s.AddLogging();
        s.AddLandBaseData(db.Options(db.SystemConnectionString));
        s.AddSingleton<IClock, SystemClock>();
        s.AddLandBaseOutbox();
        s.AddLandBaseOutboxDispatcher(new OutboxOptions { BatchSize = 100_000, MaxAttempts = 10 });
        s.AddScoped<IBusinessRules, BusinessRuleService>();
        s.AddCrmJobs();
        s.AddSingleton<ScheduledJobRunner>();
        return s.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
    }

    private static Task DispatchAsync(ServiceProvider worker) => worker.GetRequiredService<ScheduledJobRunner>().RunNowAsync("outbox-dispatch");

    [SkippableFact]
    public async Task LD007_opportunity_is_won_when_the_contract_is_signed_never_on_hold_or_deposit_and_only_once()
    {
        Skip.IfNot(db.Available, Skip_);
        var a = await ArrangeAsync(1);
        var (t, maker, approver) = (a.T, a.Maker, a.Approver);
        await HoldPolicyAsync(a);
        await ApproveRuleAsync(maker, approver, t, "SAL_QUOTATION_POLICY", new { validityHours = 72 });
        await ApproveRuleAsync(maker, approver, t, "SAL_DISCOUNT_APPROVAL", new { tiers = new object[] { new { maxPct = 10, approverRole = "NONE" } } });
        await ApproveRuleAsync(maker, approver, t, "SAL_DEPOSIT_POLICY", new { basis = "NET_PRICE_EX_VAT", maxPctOfPrice = 10, daysToPay = 7,
            daysToSignContract = 30, requireVerifiedIdentity = false });
        await SetGateAsync(a.TenantId, t.LegalEntityId, a.Tower, "DEPOSIT");
        var (seller, sellerId) = await SellerAsync(t, "ld7seller", await RoleAsync(t, "SELLER_LD007", SellerPermissions));
        await using var worker = CrmWorker();

        var o = await TenantScenario.Ok(seller.Post("/api/v1/crm/opportunities", new { customerId = a.CustA, projectId = a.Project }), Created);
        var h = await TenantScenario.Ok(seller.Post("/api/v1/sal/holds", new { propertyId = a.Units[0], customerId = a.CustA, opportunityId = o.Id }), Created);
        var tx = h.Data.GetProperty("transactionId").GetInt64();
        var q = await TenantScenario.Ok(seller.Post("/api/v1/sal/quotations", new { propertyId = a.Units[0], paymentPlanTemplateId = a.PlanId,
            customerId = a.CustA, transactionId = tx }), Created);
        var issued = await TenantScenario.Ok(seller.Post($"/api/v1/sal/quotations/{q.Id}/issue", new { rowVersion = Rv(q) }), Ok);
        await TenantScenario.Ok(seller.Post($"/api/v1/sal/quotations/{q.Id}/accept", new { rowVersion = Rv(issued), acceptanceChannel = "IN_PERSON" }), Ok);
        await seller.StepUp(TenantScenario.NewPassword);
        await TenantScenario.Ok(seller.Post("/api/v1/sal/deposits", new { transactionId = tx, amount = 300_000_000m,
            dueDate = BusinessToday.AddDays(3).ToString("yyyy-MM-dd"), signContractBy = BusinessToday.AddDays(20).ToString("yyyy-MM-dd") }), Created);

        // Hold and deposit events delivered to the CRM subscribers: the opportunity follows the deal to DEPOSIT and is NOT won.
        await DispatchAsync(worker);
        var dep = await TenantScenario.Ok(seller.Get($"/api/v1/crm/opportunities/{o.Id}"), Ok);
        Assert.Equal(("DEPOSIT", tx), (Stage(dep), dep.Data.GetProperty("transactionId").GetInt64()));

        // The sale contract of the deal is signed (M11 writes Contract.Signed in its signing transaction) → WON with reason CONTRACT_SIGNED.
        async Task<Guid> SignedEventAsync()
        {
            var ctx = DataContext.ForUser(a.TenantId, sellerId, [t.LegalEntityId], "ld007");
            var acc = new ScopedDataContextAccessor();
            acc.Set(ctx);
            await using var s = db.Session(ctx);
            return await s.InTransactionAsync(() => new OutboxWriter(s, acc, new SystemClock()).EnqueueAsync(new ContractSigned(a.TenantId, t.LegalEntityId,
                987_001, "HD-LD007", tx, a.Units[0], 4_000_000_000m, BusinessToday, 1, DateTime.UtcNow)));
        }
        await SignedEventAsync();
        await DispatchAsync(worker);
        var won = await TenantScenario.Ok(seller.Get($"/api/v1/crm/opportunities/{o.Id}"), Ok);
        Assert.Equal("WON", Stage(won));
        var row = await db.AsTenantAdminAsync(a.TenantId, [t.LegalEntityId], c => c.QuerySingleAsync<(string StageBeforeClose, string CloseNote, DateTime? ClosedAt)>(
            "SELECT StageBeforeClose, CloseNote, ClosedAt FROM crm.Opportunity WHERE Id = @Id", new { o.Id }));
        Assert.Equal("DEPOSIT", row.StageBeforeClose);
        Assert.StartsWith("CONTRACT_SIGNED", row.CloseNote);
        Assert.NotNull(row.ClosedAt);

        // Idempotent: the same event delivered again (a second Contract.Signed of the deal, or a redelivery) changes nothing – one CLOSE_WON only.
        await SignedEventAsync();
        await DispatchAsync(worker);
        Assert.Equal("WON", Stage(await TenantScenario.Ok(seller.Get($"/api/v1/crm/opportunities/{o.Id}"), Ok)));
        await using var sys = new SqlConnection(db.SystemConnectionString);
        await sys.OpenAsync();
        await sys.ExecuteAsync($"EXEC {SqlCompat.SetSessionContextProcedure} N'IsSystem', 1");
        Assert.Equal(1, await sys.ExecuteScalarAsync<int>("""
            SELECT COUNT(*) FROM core.AuditLog WHERE TenantId = @TenantId AND EntityName = 'crm.Opportunity' AND EntityId = @Id AND Action = 'CLOSE_WON'
            """, new { a.TenantId, o.Id }));
        Assert.Equal(1, await sys.ExecuteScalarAsync<int>("""
            SELECT COUNT(*) FROM core.OutboxMessage WHERE TenantId = @TenantId AND EventType = 'Opportunity.StageChanged'
              AND PayloadJson LIKE @opp AND PayloadJson LIKE '%"toStage":"WON"%'
            """, new { a.TenantId, opp = $"%\"opportunityId\":{o.Id},%" }));
        // Every pending event was delivered (none left failing in the CRM handler).
        Assert.Equal(0, await sys.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM core.OutboxMessage WHERE TenantId = @TenantId AND Status <> 'PUBLISHED'", new { a.TenantId }));
    }
}
