using Dapper;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.Platform.Formulas;
using LandBase.Platform.Rules;
using LandBase.Platform.Rules.Engine;
using LandBase.SharedKernel;
using Microsoft.Data.SqlClient;

namespace LandBase.IntegrationTests;

/// <summary>
/// LD-060 Business Rule Engine against SQL Server, called directly (no module calls it yet): the company A / B / C rule sets of the LD-060 table,
/// the simulation gate, FORMULA() cycles refused at save, fail-closed, no retroactive effect of a new version (LD-061), append-only log.
/// </summary>
[Collection(SqlCollection.Name)]
public sealed class RuleEngineTests(SqlFixture db)
{
    private SqlFixture.Seed S => db.Data;
    private static readonly DateOnly D = new(2027, 1, 4);   // a Monday
    private static readonly TimeSpan Vn = TimeSpan.FromHours(7);

    private DataContext Maker => DataContext.ForUser(S.TenantA, S.MakerA, [S.Le1, S.Le2]);
    private DataContext Approver => DataContext.ForUser(S.TenantA, S.ApproverA, [S.Le1, S.Le2]);

    private static readonly ModuleRegistry Registry = BuildRegistry();

    private static ModuleRegistry BuildRegistry()
    {
        var r = new ModuleRegistry();
        ExtensionPointCatalog.Register(r);
        return r;
    }

    private static long NewProject() => Random.Shared.NextInt64(10_000_000, 900_000_000);

    private sealed record Services(RuleEngine Engine, RuleEngineAdministration EngineAdmin, RuleAdministration Rules, InlineWorkflow Workflow);

    private static Services For(IDbSession s, DataContext c)
    {
        var acc = new ScopedDataContextAccessor();
        acc.Set(c);
        var conditions = new FormulaConditionEvaluator(new FormulaStore(s, []));
        var engine = new RuleEngine(s, acc, Registry, new BusinessRuleService(s, acc), conditions, new SystemClock());
        var engineAdmin = new RuleEngineAdministration(s, new AllowAllPermissions(), Registry, conditions, engine);
        var wf = new InlineWorkflow(s, acc);
        return new Services(engine, engineAdmin, new RuleAdministration(s, acc, new AllowAllPermissions(), new AuditWriter(s, acc), wf, engineAdmin), wf);
    }

    private async Task SyncAsync()
    {
        await using var s = db.Session(DataContext.System());
        await new RuleDefinitionRegistrar(s, Registry).SyncAsync();
    }

    private async Task<long> DraftAsync(string point, RuleScope scope, string value, DateOnly from)
    {
        await using var s = db.Session(Maker);
        return await For(s, Maker).Rules.CreateDraftAsync(new CreateRuleVersionRequest("BRE." + point, scope, value, from, null, null, "LD-060 test"));
    }

    private async Task<RuleSimulationResult> SimulateAsync(long id, params Dictionary<string, object?>[] inputs)
    {
        await using var s = db.Session(Maker);
        return await For(s, Maker).EngineAdmin.SimulateVersionAsync(id,
            new RuleSimulationRequest(inputs.Select(i => (IReadOnlyDictionary<string, object?>)i).ToList(), null, null, null));
    }

    private async Task SubmitAsync(long id)
    {
        await using var s = db.Session(Maker);
        await For(s, Maker).Rules.SubmitAsync(id);
    }

    private async Task ApproveAsync(long id)
    {
        await using var s = db.Session(Approver);
        await For(s, Approver).Rules.ApproveAsync(id);
    }

    /// <summary>Draft → simulate → submit → approve (the LD-060 workflow).</summary>
    private async Task<long> ActivateAsync(string point, RuleScope scope, string value, DateOnly from, Dictionary<string, object?> sample)
    {
        var id = await DraftAsync(point, scope, value, from);
        await SimulateAsync(id, sample);
        await SubmitAsync(id);
        await ApproveAsync(id);
        return id;
    }

    private async Task<RuleDecision> EvaluateAsync(string point, RuleScope scope, DateOnly date, Dictionary<string, object?> inputs,
        DateTimeOffset? at = null)
    {
        await using var s = db.Session(Maker);
        return await s.InTransactionAsync(() => For(s, Maker).Engine.EvaluateAsync(point, inputs, new RuleEngineContext(scope, date, at)));
    }

    private async Task<(long? VersionId, string Action, bool FailClosed, string Mode)> LogRowAsync(long id)
    {
        return await db.AsTenantAdminAsync(S.TenantA, [S.Le1, S.Le2], c => c.QuerySingleAsync<(long?, string, bool, string)>(
            "SELECT VersionId, Action, FailClosed, Mode FROM core.RuleEngineEvaluation WHERE Id = @id", new { id }));
    }

    private const string CompanyA = """
        {"rules":[{"code":"MIN_DEPOSIT","name":"Cọc tối thiểu 50 triệu","when":"AMOUNT < 50000000",
                   "then":{"type":"BLOCK","code":"SAL_DEPOSIT_BELOW_MIN","message":"Tiền cọc tối thiểu 50.000.000 đ."}}]}
        """;

    private const string CompanyC = """
        {"rules":[{"code":"OFF_HOURS","name":"Cọc ngoài giờ hành chính","when":"NOT(ISBUSINESSHOURS(OCCURRED_AT))",
                   "then":{"type":"REQUIRE_APPROVAL","workflowCode":"SAL_DEPOSIT","message":"Cọc ngoài giờ hành chính cần duyệt."}}]}
        """;

    private static string CompanyB(string vipFormula) => $$$"""
        {"rules":[{"code":"HOLD_APPROVAL","priority":10,"when":"PRICE > FORMULA(\"{{{vipFormula}}}\")",
                   "then":{"type":"REQUIRE_APPROVAL","workflowCode":"SAL_HOLD_VIP"},"else":{"type":"REQUIRE_APPROVAL","workflowCode":"SAL_HOLD"}}]}
        """;

    /// <summary>An approved formula of tenant A inserted directly (the formula engine itself is covered by FormulaEngineTests).</summary>
    private async Task<string> FormulaAsync(string expression, string resultType, string status = "APPROVED", string? references = null, string? code = null)
    {
        code ??= "BRE_T_" + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();
        await using var s = db.Session(Maker);
        var formulaId = await s.Connection.ExecuteScalarAsync<long?>("SELECT Id FROM core.Formula WHERE FormulaCode = @code", new { code })
            ?? await s.Connection.ExecuteScalarAsync<long>("""
                INSERT core.Formula (TenantId, FormulaCode, Name, GroupCode, ResultType, LatestVersionNo, CreatedBy)
                OUTPUT inserted.Id VALUES (@TenantId, @code, @code, 'OTHER', @resultType, 1, @MakerA);
                """, new { TenantId = S.TenantA, code, resultType, S.MakerA });
        await s.Connection.ExecuteAsync("""
            INSERT core.FormulaVersion (TenantId, FormulaId, VersionNo, Expression, EffectiveFrom, ReferencesJson, Status, ApprovedBy, ApprovedAt, CreatedBy)
            VALUES (@TenantId, @formulaId, 1, @expression, '2020-01-01', @references, @status,
                    CASE WHEN @status = 'APPROVED' THEN @MakerA END, CASE WHEN @status = 'APPROVED' THEN SYSUTCDATETIME() END, @MakerA);
            """, new { TenantId = S.TenantA, formulaId, expression, references, status, S.MakerA });
        return code;
    }

    [SkippableFact]
    public async Task Company_A_B_and_C_rule_sets_give_the_decisions_of_the_LD060_table()
    {
        Skip.IfNot(db.Available, $"{SqlFixture.EnvVar} not set");
        await SyncAsync();
        RuleScope a = new(S.Le1, NewProject()), b = new(S.Le2, NewProject()), c = new(S.Le1, NewProject());
        var monday10 = new DateTimeOffset(2027, 1, 4, 10, 0, 0, Vn);

        // A: SAL.DEPOSIT.CREATE – IF amount < 50 000 000 THEN BLOCK("SAL_DEPOSIT_BELOW_MIN")
        var aVersion = await ActivateAsync("SAL.DEPOSIT.CREATE", a, CompanyA, D, new() { ["AMOUNT"] = 10_000_000m });
        var blocked = await EvaluateAsync("SAL.DEPOSIT.CREATE", a, D, new() { ["AMOUNT"] = 49_999_999m, ["PRICE"] = 3_000_000_000m }, monday10);
        Assert.Equal((RuleActionTypes.Block, "SAL_DEPOSIT_BELOW_MIN"), (blocked.Action.Type, blocked.Action.Code));
        Assert.Equal(("MIN_DEPOSIT", aVersion, false), (blocked.DecidingRule, blocked.VersionId, blocked.FailClosed));
        Assert.False(blocked.MayProceed);
        var allowed = await EvaluateAsync("SAL.DEPOSIT.CREATE", a, D, new() { ["AMOUNT"] = 50_000_000m }, monday10);
        Assert.Equal(RuleActionTypes.Allow, allowed.Action.Type);
        Assert.Equal((aVersion, "BLOCK", false, "LIVE"), await LogRowAsync(blocked.EvaluationId!.Value));
        Assert.Equal((aVersion, "ALLOW", false, "LIVE"), await LogRowAsync(allowed.EvaluationId!.Value));

        // B: SAL.HOLD.CREATE – IF price > 10 tỷ THEN REQUIRE_APPROVAL("SAL_HOLD_VIP") ELSE REQUIRE_APPROVAL("SAL_HOLD"); the threshold is a formula
        var vip = await FormulaAsync("10000000000", "DECIMAL");
        await ActivateAsync("SAL.HOLD.CREATE", b, CompanyB(vip), D, new() { ["PRICE"] = 12_000_000_000m });
        var vipHold = await EvaluateAsync("SAL.HOLD.CREATE", b, D, new() { ["PRICE"] = 12_000_000_000m });
        Assert.Equal((RuleActionTypes.RequireApproval, "SAL_HOLD_VIP"), (vipHold.Action.Type, vipHold.Action.WorkflowCode));
        var normalHold = await EvaluateAsync("SAL.HOLD.CREATE", b, D, new() { ["PRICE"] = 3_000_000_000m });
        Assert.Equal((RuleActionTypes.RequireApproval, "SAL_HOLD"), (normalHold.Action.Type, normalHold.Action.WorkflowCode));
        Assert.Equal(false, Assert.Single(normalHold.Rules).ConditionValue);

        // C: SAL.DEPOSIT.CREATE – IF NOT(isBusinessHours(now)) THEN REQUIRE_APPROVAL("SAL_DEPOSIT")
        await ActivateAsync("SAL.DEPOSIT.CREATE", c, CompanyC, D, new() { ["AMOUNT"] = 1m, ["OCCURRED_AT"] = "2027-01-09T10:00:00+07:00" });
        Assert.Equal(RuleActionTypes.Allow, (await EvaluateAsync("SAL.DEPOSIT.CREATE", c, D, new() { ["AMOUNT"] = 1m }, monday10)).Action.Type);
        var saturday = await EvaluateAsync("SAL.DEPOSIT.CREATE", c, D, new() { ["AMOUNT"] = 1m }, new DateTimeOffset(2027, 1, 9, 10, 0, 0, Vn));
        Assert.Equal((RuleActionTypes.RequireApproval, "SAL_DEPOSIT"), (saturday.Action.Type, saturday.Action.WorkflowCode));
        var evening = await EvaluateAsync("SAL.DEPOSIT.CREATE", c, D, new() { ["AMOUNT"] = 1m, ["OCCURRED_AT"] = "2027-01-04T17:45:00+07:00" });
        Assert.Equal(RuleActionTypes.RequireApproval, evening.Action.Type);

        // Each scope only sees its own rule set; an unconfigured point / scope adds nothing (and is still logged).
        Assert.Equal(RuleActionTypes.Allow, (await EvaluateAsync("SAL.DEPOSIT.CREATE", c, D, new() { ["AMOUNT"] = 1_000m }, monday10)).Action.Type);
        var none = await EvaluateAsync("SAL.DEPOSIT.CREATE", new RuleScope(S.Le2, NewProject()), D, new() { ["AMOUNT"] = 1m });
        Assert.Equal((RuleActionTypes.Allow, (long?)null), (none.Action.Type, none.VersionId));
        Assert.Equal((null, "ALLOW", false, "LIVE"), await LogRowAsync(none.EvaluationId!.Value));
        // a rule set is not effective before its date
        Assert.Equal(RuleActionTypes.Allow, (await EvaluateAsync("SAL.DEPOSIT.CREATE", a, D.AddDays(-1), new() { ["AMOUNT"] = 1m })).Action.Type);
    }

    [SkippableFact]
    public async Task A_rule_set_cannot_be_submitted_or_activated_without_a_recorded_simulation()
    {
        Skip.IfNot(db.Available, $"{SqlFixture.EnvVar} not set");
        await SyncAsync();
        var scope = new RuleScope(S.Le1, NewProject());
        var id = await DraftAsync("SAL.DEPOSIT.CREATE", scope, CompanyA, D);
        Assert.Equal("RULE_NOT_SIMULATED", (await Assert.ThrowsAsync<BusinessRuleException>(() => SubmitAsync(id))).Code);

        // live evaluations of the point exist (other tests / earlier calls); replaying the last N is read-only and counts as a simulation
        await EvaluateAsync("SAL.DEPOSIT.CREATE", scope, D, new() { ["AMOUNT"] = 20_000_000m });
        await using (var s = db.Session(Maker))
        {
            var sim = await For(s, Maker).EngineAdmin.SimulateVersionAsync(id, new RuleSimulationRequest(
                [new Dictionary<string, object?> { ["AMOUNT"] = 60_000_000m }], 3, null, null));
            Assert.Equal("DRAFT", sim.Status);
            Assert.Equal(RuleActionTypes.Allow, sim.Cases[0].Action.Type);
            Assert.Contains(sim.Cases, x => x.Source == "RECORD");
            Assert.Equal(RuleActionTypes.Block, sim.Action.Type);   // the replayed 20 000 000 would be blocked
            Assert.Equal((id, "BLOCK", false, "SIMULATION"), await LogRowAsync(sim.SimulationId));
            // a simulation never applies the version
            Assert.Null(await new BusinessRuleService(s, Acc(Maker)).ResolveAsync("BRE.SAL.DEPOSIT.CREATE", scope, D));
            // only rule sets of extension points are simulated
            var plain = await s.Connection.ExecuteScalarAsync<long>(
                "SELECT TOP 1 v.Id FROM core.BusinessRuleVersion v JOIN core.BusinessRuleDefinition d ON d.Id = v.DefinitionId WHERE d.RuleCode NOT LIKE 'BRE.%'");
            if (plain > 0)
                Assert.Equal("RULE_NOT_EXTENSION_POINT", (await Assert.ThrowsAsync<BusinessRuleException>(() =>
                    For(s, Maker).EngineAdmin.SimulateVersionAsync(plain, new RuleSimulationRequest(null, 1, null, null)))).Code);
        }
        await SubmitAsync(id);
        await ApproveAsync(id);

        // approval re-checks the gate: a version pushed to PENDING_APPROVAL without simulation (bypassing submit) is not activated
        var bypass = await DraftAsync("SAL.DEPOSIT.CREATE", new RuleScope(S.Le1, NewProject()), CompanyA, D);
        await db.AsTenantAdminAsync(S.TenantA, [S.Le1, S.Le2], c => c.ExecuteAsync(
            "UPDATE core.BusinessRuleVersion SET Status = 'PENDING_APPROVAL', SubmittedBy = @MakerA WHERE Id = @bypass", new { S.MakerA, bypass }));
        await using (var s = db.Session(Maker))
        {
            var services = For(s, Maker);
            await services.Workflow.SubmitAsync(new WorkflowSubmission(BusinessRuleWorkflow.DocumentType, bypass, "x", ExcludedApproverIds: [S.MakerA]));
        }
        Assert.Equal("RULE_NOT_SIMULATED", (await Assert.ThrowsAsync<BusinessRuleException>(() => ApproveAsync(bypass))).Code);
        Assert.Equal("PENDING_APPROVAL", await db.AsTenantAdminAsync(S.TenantA, [S.Le1, S.Le2], c =>
            c.ExecuteScalarAsync<string>("SELECT Status FROM core.BusinessRuleVersion WHERE Id = @bypass", new { bypass })));
    }

    private static ScopedDataContextAccessor Acc(DataContext c)
    {
        var acc = new ScopedDataContextAccessor();
        acc.Set(c);
        return acc;
    }

    [SkippableFact]
    public async Task Saving_a_rule_set_refuses_a_FORMULA_cycle_invalid_conditions_and_actions_outside_the_closed_set()
    {
        Skip.IfNot(db.Available, $"{SqlFixture.EnvVar} not set");
        await SyncAsync();
        var scope = new RuleScope(S.Le1, NewProject());
        // two draft formulas calling each other (only possible bypassing the formula service, which refuses it as well)
        var x = "BRE_CYC_X_" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var y = "BRE_CYC_Y_" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        await FormulaAsync($"FORMULA(\"{y}\")", "BOOLEAN", "DRAFT", $"[\"{y}\"]", x);
        await FormulaAsync($"FORMULA(\"{x}\")", "BOOLEAN", "DRAFT", $"[\"{x}\"]", y);
        var cyclic = $$$"""{"rules":[{"code":"CYC","when":"FORMULA(\"{{{x}}}\")","then":{"type":"BLOCK","code":"NO_GO","message":"x"}}]}""";
        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() => DraftAsync("SAL.DEPOSIT.CREATE", scope, cyclic, D));
        Assert.Equal("FORMULA_CYCLE", ex.Code);
        Assert.Contains(x, ex.Message);

        async Task<string> Refused(string value) =>
            (await Assert.ThrowsAsync<BusinessRuleException>(() => DraftAsync("SAL.DEPOSIT.CREATE", scope, value, D))).Code;
        Assert.Equal("RULE_CONDITION_INVALID", await Refused("""{"rules":[{"code":"R1","when":"AMOUNT +","then":{"type":"ALLOW"}}]}"""));
        Assert.Equal("RULE_CONDITION_INVALID", await Refused("""{"rules":[{"code":"R1","when":"UNKNOWN_FIELD > 1","then":{"type":"ALLOW"}}]}"""));
        Assert.Equal("RULE_CONDITION_INVALID", await Refused("""{"rules":[{"code":"R1","when":"AMOUNT + 1","then":{"type":"ALLOW"}}]}"""));   // not boolean
        Assert.Equal("RULE_SCHEMA_INVALID", await Refused("""{"rules":[{"code":"R1","when":"TRUE","then":{"type":"EVALUATE_AGAIN"}}]}"""));
        Assert.Equal("RULE_SET_INVALID", await Refused("""{"rules":[{"code":"R1","when":"TRUE","then":{"type":"BLOCK","code":"X_Y"}}]}"""));
    }

    [SkippableFact]
    public async Task A_new_version_applies_from_its_date_only_and_past_evaluations_keep_their_version()
    {
        Skip.IfNot(db.Available, $"{SqlFixture.EnvVar} not set");
        await SyncAsync();
        var scope = new RuleScope(S.Le2, NewProject());
        var v1 = await ActivateAsync("SAL.DEPOSIT.CREATE", scope, CompanyA, D, new() { ["AMOUNT"] = 1m });
        var before = await EvaluateAsync("SAL.DEPOSIT.CREATE", scope, D.AddDays(10), new() { ["AMOUNT"] = 40_000_000m });
        Assert.Equal((RuleActionTypes.Block, v1, 1), (before.Action.Type, before.VersionId, before.VersionNo));

        var lowered = CompanyA.Replace("50000000", "30000000");
        var v2 = await ActivateAsync("SAL.DEPOSIT.CREATE", scope, lowered, D.AddDays(30), new() { ["AMOUNT"] = 1m });
        // a transaction dated before the new version keeps the old rule; one dated on / after it gets the new one
        var old = await EvaluateAsync("SAL.DEPOSIT.CREATE", scope, D.AddDays(10), new() { ["AMOUNT"] = 40_000_000m });
        Assert.Equal((RuleActionTypes.Block, v1), (old.Action.Type, old.VersionId));
        var @new = await EvaluateAsync("SAL.DEPOSIT.CREATE", scope, D.AddDays(30), new() { ["AMOUNT"] = 40_000_000m });
        Assert.Equal((RuleActionTypes.Allow, v2, 2), (@new.Action.Type, @new.VersionId, @new.VersionNo));
        // the recorded decision is untouched
        Assert.Equal((v1, "BLOCK", false, "LIVE"), await LogRowAsync(before.EvaluationId!.Value));
    }

    [SkippableFact]
    public async Task An_evaluation_error_fails_closed_and_the_log_is_append_only()
    {
        Skip.IfNot(db.Available, $"{SqlFixture.EnvVar} not set");
        await SyncAsync();
        var scope = new RuleScope(S.Le1, NewProject());
        const string divides = """
            {"rules":[{"code":"RATIO","when":"AMOUNT / (PRICE - PRICE) > 0.1","then":{"type":"ALLOW"}},
                      {"code":"ALWAYS_OK","priority":999,"when":"TRUE","then":{"type":"ALLOW"}}]}
            """;
        var id = await ActivateAsync("SAL.DEPOSIT.CREATE", scope, divides, D, new() { ["AMOUNT"] = 1m, ["PRICE"] = 1m });
        var r = await EvaluateAsync("SAL.DEPOSIT.CREATE", scope, D, new() { ["AMOUNT"] = 1m, ["PRICE"] = 5m });
        Assert.Equal((RuleActionTypes.RequireApproval, "SAL_DEPOSIT", true), (r.Action.Type, r.Action.WorkflowCode, r.FailClosed));
        Assert.Equal("FORMULA_DIVIDE_BY_ZERO", r.Rules.Single(o => o.RuleCode == "RATIO").ErrorCode);
        Assert.Equal((id, "REQUIRE_APPROVAL", true, "LIVE"), await LogRowAsync(r.EvaluationId!.Value));
        // a missing required input as well
        var missing = await EvaluateAsync("SAL.DEPOSIT.CREATE", scope, D, new() { ["PRICE"] = 5m });
        Assert.Equal((RuleActionTypes.RequireApproval, true), (missing.Action.Type, missing.FailClosed));

        await using var s = db.Session(Maker);
        var update = await Assert.ThrowsAsync<SqlException>(() => s.Connection.ExecuteAsync(
            "UPDATE core.RuleEngineEvaluation SET Action = 'ALLOW' WHERE Id = @Id", new { Id = r.EvaluationId }));
        Assert.Equal(229, update.Number);   // permission denied (V177)
        var delete = await Assert.ThrowsAsync<SqlException>(() => s.Connection.ExecuteAsync(
            "DELETE core.RuleEngineEvaluation WHERE Id = @Id", new { Id = r.EvaluationId }));
        Assert.Equal(229, delete.Number);
    }
}
