using Dapper;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.Platform.Integration;
using LandBase.Platform.Rules;
using LandBase.SharedKernel;
using Microsoft.Data.SqlClient;

namespace LandBase.IntegrationTests;

[Collection(SqlCollection.Name)]
public sealed class BusinessRuleTests(SqlFixture db)
{
    private SqlFixture.Seed S => db.Data;
    private static readonly DateOnly D = new(2027, 1, 1);

    private DataContext Maker => DataContext.ForUser(S.TenantA, S.MakerA, [S.Le1, S.Le2]);
    private DataContext Approver => DataContext.ForUser(S.TenantA, S.ApproverA, [S.Le1, S.Le2]);

    private async Task<string> DefineAsync()
    {
        var code = "TEST_" + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();
        var registry = new ModuleRegistry();
        registry.AddRuleDefinition(new BusinessRuleDefinition(code, "SYSTEM", code, "test", "{}", "LEGAL_ENTITY,PROJECT", "PL"));
        await using var s = db.Session(DataContext.System());
        Assert.Equal(1, await new RuleDefinitionRegistrar(s, registry).SyncAsync());
        Assert.Equal(0, await new RuleDefinitionRegistrar(s, registry).SyncAsync()); // unchanged definition: no write
        return code;
    }

    private async Task<long> CreateAndSubmitAsync(string code, RuleScope scope, string value, DateOnly from, DateOnly? to = null)
    {
        await using var s = db.Session(Maker);
        var admin = Admin(s, Maker);
        var id = await admin.CreateDraftAsync(new CreateRuleVersionRequest(code, scope, value, from, to, "test", null));
        await admin.SubmitAsync(id);
        return id;
    }

    private async Task ApproveAsync(long id)
    {
        await using var s = db.Session(Approver);
        await Admin(s, Approver).ApproveAsync(id);
    }

    private static RuleAdministration Admin(IDbSession s, DataContext c)
    {
        var acc = new ScopedDataContextAccessor();
        acc.Set(c);
        return new RuleAdministration(s, acc, new AllowAllPermissions(), new AuditWriter(s, acc), new InlineWorkflow(s, acc));
    }

    private async Task<ResolvedRule?> ResolveAsync(string code, RuleScope scope, DateOnly date, DataContext? ctx = null)
    {
        var c = ctx ?? Maker;
        await using var s = db.Session(c);
        var acc = new ScopedDataContextAccessor();
        acc.Set(c);
        return await new BusinessRuleService(s, acc).ResolveAsync(code, scope, date);
    }

    [SkippableFact]
    public async Task Missing_rule_blocks_instead_of_defaulting()
    {
        Skip.IfNot(db.Available, $"{SqlFixture.EnvVar} not set");
        var code = await DefineAsync();
        await using var s = db.Session(Maker);
        var acc = new ScopedDataContextAccessor();
        acc.Set(Maker);
        var ex = await Assert.ThrowsAsync<RuleNotConfiguredException>(() => new BusinessRuleService(s, acc).RequireAsync(code, new(S.Le1), D));
        Assert.Equal("RULE_NOT_CONFIGURED", ex.Code);
    }

    [SkippableFact]
    public async Task Draft_and_pending_versions_do_not_apply_and_the_maker_cannot_approve()
    {
        Skip.IfNot(db.Available, $"{SqlFixture.EnvVar} not set");
        var code = await DefineAsync();
        var id = await CreateAndSubmitAsync(code, new(S.Le1), """{"v":1}""", D);
        Assert.Null(await ResolveAsync(code, new(S.Le1), D));

        await using (var s = db.Session(Maker))
            Assert.Equal("SELF_APPROVAL_FORBIDDEN", (await Assert.ThrowsAsync<BusinessRuleException>(() => Admin(s, Maker).ApproveAsync(id))).Code);

        await ApproveAsync(id);
        var r = await ResolveAsync(code, new(S.Le1), D);
        Assert.NotNull(r);
        Assert.Equal("""{"v":1}""", r.ValueJson);
        Assert.Null(await ResolveAsync(code, new(S.Le1), D.AddDays(-1))); // not effective yet
        Assert.Null(await ResolveAsync(code, new(S.Le2), D));             // other legal entity
    }

    [SkippableFact]
    public async Task The_most_specific_scope_wins_and_other_tenants_never_see_the_rule()
    {
        Skip.IfNot(db.Available, $"{SqlFixture.EnvVar} not set");
        var code = await DefineAsync();
        await ApproveAsync(await CreateAndSubmitAsync(code, new(), """{"v":"tenant"}""", D));
        await ApproveAsync(await CreateAndSubmitAsync(code, new(S.Le1), """{"v":"le"}""", D));
        await ApproveAsync(await CreateAndSubmitAsync(code, new(ProjectId: 77), """{"v":"project"}""", D));

        Assert.Equal("""{"v":"tenant"}""", (await ResolveAsync(code, new(S.Le2), D))!.ValueJson);
        Assert.Equal("""{"v":"le"}""", (await ResolveAsync(code, new(S.Le1), D))!.ValueJson);
        Assert.Equal("""{"v":"project"}""", (await ResolveAsync(code, new(S.Le1, 77), D))!.ValueJson);
        Assert.Null(await ResolveAsync(code, new(S.Le3), D, DataContext.ForUser(S.TenantB, S.UserB, [S.Le3])));
    }

    [SkippableFact]
    public async Task A_new_version_closes_the_open_ended_one_and_an_overlap_is_refused()
    {
        Skip.IfNot(db.Available, $"{SqlFixture.EnvVar} not set");
        var code = await DefineAsync();
        await ApproveAsync(await CreateAndSubmitAsync(code, new(S.Le1), """{"v":1}""", D));
        await ApproveAsync(await CreateAndSubmitAsync(code, new(S.Le1), """{"v":2}""", D.AddMonths(6)));

        Assert.Equal("""{"v":1}""", (await ResolveAsync(code, new(S.Le1), D.AddMonths(6).AddDays(-1)))!.ValueJson);
        Assert.Equal("""{"v":2}""", (await ResolveAsync(code, new(S.Le1), D.AddMonths(6)))!.ValueJson);

        var backdated = await CreateAndSubmitAsync(code, new(S.Le1), """{"v":3}""", D.AddMonths(1), D.AddMonths(2));
        var ex = await Assert.ThrowsAsync<ConflictException>(() => ApproveAsync(backdated));
        Assert.Equal("RULE_VERSION_OVERLAP", ex.Code);
    }

    [SkippableFact]
    public async Task An_approved_version_cannot_be_edited_even_with_direct_sql()
    {
        Skip.IfNot(db.Available, $"{SqlFixture.EnvVar} not set");
        var code = await DefineAsync();
        var id = await CreateAndSubmitAsync(code, new(S.Le1), """{"v":1}""", D);
        await ApproveAsync(id);
        await using var s = db.Session(Maker);
        var ex = await Assert.ThrowsAsync<SqlException>(() => s.Connection.ExecuteAsync(
            """UPDATE core.BusinessRuleVersion SET ValueJson = N'{"v":9}' WHERE Id = @id""", new { id }));
        Assert.Equal(51001, ex.Number);
        var ex2 = await Assert.ThrowsAsync<SqlException>(() => s.Connection.ExecuteAsync(
            "UPDATE core.BusinessRuleVersion SET EffectiveFrom = DATEADD(day, -30, EffectiveFrom) WHERE Id = @id", new { id }));
        Assert.Equal(51001, ex2.Number);
    }

    [SkippableFact]
    public async Task Evaluations_are_recorded_and_append_only()
    {
        Skip.IfNot(db.Available, $"{SqlFixture.EnvVar} not set");
        var code = await DefineAsync();
        await ApproveAsync(await CreateAndSubmitAsync(code, new(S.Le1), """{"v":1}""", D));
        await using var s = db.Session(Maker);
        var acc = new ScopedDataContextAccessor();
        acc.Set(Maker);
        var svc = new BusinessRuleService(s, acc);
        var rule = await svc.RequireAsync(code, new(S.Le1), D);
        await svc.RecordEvaluationAsync(rule, "TestDoc", 42, "{}", """{"ok":true}""");
        Assert.Equal(1, await s.Connection.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM core.BusinessRuleEvaluation WHERE RuleCode = @code AND EntityId = 42", new { code }));
        await Assert.ThrowsAsync<SqlException>(() => s.Connection.ExecuteAsync("DELETE FROM core.BusinessRuleEvaluation WHERE RuleCode = @code", new { code }));
    }
}

[Collection(SqlCollection.Name)]
public sealed class OutboxTests(SqlFixture db)
{
    private sealed record TestEvent(long TenantId, long? LegalEntityId, string Marker) : IIntegrationEvent
    {
        public string EventType => "Test.Happened";
        public int EventVersion => 1;
    }

    private (DbSession Session, OutboxWriter Outbox) Open()
    {
        var c = DataContext.ForUser(db.Data.TenantA, db.Data.MakerA, [db.Data.Le1], "corr-1");
        var acc = new ScopedDataContextAccessor();
        acc.Set(c);
        var s = db.Session(c);
        return (s, new OutboxWriter(s, acc, new SystemClock()));
    }

    private async Task<int> CountAsync(string marker)
    {
        await using var conn = new SqlConnection(db.SystemConnectionString);
        await conn.OpenAsync();
        await conn.ExecuteAsync($"EXEC {SqlCompat.SetSessionContextProcedure} N'IsSystem', 1");
        return await conn.ExecuteScalarAsync<int>($"SELECT COUNT(*) FROM core.OutboxMessage WHERE {SqlCompat.JsonValue("PayloadJson", "$.marker")} = @marker", new { marker });
    }

    [SkippableFact]
    public async Task Events_are_written_only_with_the_business_transaction()
    {
        Skip.IfNot(db.Available, $"{SqlFixture.EnvVar} not set");
        var (s, outbox) = Open();
        await using (s)
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => outbox.EnqueueAsync(new TestEvent(db.Data.TenantA, db.Data.Le1, "no-tx")));

            await Assert.ThrowsAsync<ApplicationException>(() => s.InTransactionAsync(async () =>
            {
                await outbox.EnqueueAsync(new TestEvent(db.Data.TenantA, db.Data.Le1, "rolled-back"));
                throw new ApplicationException("business failure");
            }));

            await s.InTransactionAsync(() => outbox.EnqueueAsync(new TestEvent(db.Data.TenantA, db.Data.Le1, "committed")));
        }
        Assert.Equal(0, await CountAsync("no-tx"));
        Assert.Equal(0, await CountAsync("rolled-back"));
        Assert.Equal(1, await CountAsync("committed"));
    }

    [SkippableFact]
    public async Task An_event_for_another_tenant_is_refused()
    {
        Skip.IfNot(db.Available, $"{SqlFixture.EnvVar} not set");
        var (s, outbox) = Open();
        await using (s)
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                s.InTransactionAsync(() => outbox.EnqueueAsync(new TestEvent(db.Data.TenantB, null, "other-tenant"))));
    }
}
