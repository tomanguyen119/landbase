using LandBase.Platform.Abstractions;
using LandBase.Platform.Formulas;
using LandBase.Platform.Formulas.Engine;
using LandBase.Platform.Rules.Engine;
using LandBase.SharedKernel;

namespace LandBase.UnitTests;

/// <summary>LD-060 Business Rule Engine: combination, fail-closed, rule set validation, reachable FORMULA() cycles, ISBUSINESSHOURS.</summary>
public sealed class RuleEngineTests
{
    private static readonly DateOnly D = new(2027, 1, 4);   // Monday

    // ------------------------------------------------------------------------------------------------------------------ combination

    private static RuleOutcome O(string code, RuleAction a, int priority = 0) => new(code, null, priority, true, a);

    [Fact]
    public void The_strictest_action_wins()
    {
        var outcomes = new[]
        {
            O("A", RuleAction.Allow, 999), O("W", RuleAction.Warn("x"), 500), O("R", RuleAction.RequireApproval("WF"), 100),
            O("B", RuleAction.Block("NO", "no"), 0),
        };
        var (action, decisive) = RuleCombiner.Combine(outcomes);
        Assert.Equal(RuleActionTypes.Block, action.Type);
        Assert.Equal("B", decisive!.RuleCode);
        Assert.Equal(RuleActionTypes.RequireApproval, RuleCombiner.Combine(outcomes[..3]).Action.Type);
        Assert.Equal(RuleActionTypes.Warn, RuleCombiner.Combine(outcomes[..2]).Action.Type);
        Assert.Equal(RuleActionTypes.Allow, RuleCombiner.Combine([]).Action.Type);
    }

    [Fact]
    public void Priority_breaks_a_tie_between_equally_strict_actions_then_the_rule_code()
    {
        var (a, d) = RuleCombiner.Combine([O("LOW", RuleAction.RequireApproval("SAL_HOLD"), 10), O("HIGH", RuleAction.RequireApproval("SAL_HOLD_VIP"), 20)]);
        Assert.Equal("SAL_HOLD_VIP", a.WorkflowCode);
        Assert.Equal("HIGH", d!.RuleCode);
        Assert.Equal("A1", RuleCombiner.Combine([O("B1", RuleAction.Warn("b"), 5), O("A1", RuleAction.Warn("a"), 5)]).Decisive!.RuleCode);
        Assert.Equal(new[] { 0, 1, 2, 3 }, RuleActionTypes.All.Select(RuleActionTypes.Severity));
    }

    // ------------------------------------------------------------------------------------------------------------------ rule set

    [Fact]
    public void A_rule_set_takes_only_the_closed_action_set_with_its_required_fields()
    {
        var ok = RuleSet.Parse("""
            {"rules":[{"code":"VIP","priority":20,"when":"PRICE > 10000000000","then":{"type":"REQUIRE_APPROVAL","workflowCode":"sal_hold_vip"},
                       "else":{"type":"REQUIRE_APPROVAL","workflowCode":"SAL_HOLD"}}]}
            """);
        Assert.Equal("SAL_HOLD_VIP", ok.Rules[0].Then.WorkflowCode);
        Assert.Equal("SAL_HOLD", ok.Rules[0].Else!.WorkflowCode);

        static Dictionary<string, string[]> Errors(string json) =>
            Assert.Throws<BusinessRuleException>(() => RuleSet.Parse(json)).Details!.ToDictionary(kv => kv.Key, kv => kv.Value);
        Assert.Contains("rules[0].then.type", Errors("""{"rules":[{"code":"X1","when":"TRUE","then":{"type":"CALL_ENGINE"}}]}""").Keys);
        Assert.Contains("rules[0].then.workflowCode", Errors("""{"rules":[{"code":"X1","when":"TRUE","then":{"type":"REQUIRE_APPROVAL"}}]}""").Keys);
        var block = Errors("""{"rules":[{"code":"X1","when":"TRUE","then":{"type":"BLOCK"}}]}""");
        Assert.Contains("rules[0].then.code", block.Keys);
        Assert.Contains("rules[0].then.message", block.Keys);
        Assert.Contains("rules[0].then.message", Errors("""{"rules":[{"code":"X1","when":"TRUE","then":{"type":"WARN"}}]}""").Keys);
        Assert.Contains("rules[1].code", Errors("""
            {"rules":[{"code":"X1","when":"TRUE","then":{"type":"ALLOW"}},{"code":"X1","when":"TRUE","then":{"type":"ALLOW"}}]}
            """).Keys);
        Assert.Contains("rules", Errors("""{"rules":[]}""").Keys);
        Assert.Equal("RULE_SET_INVALID", Assert.Throws<BusinessRuleException>(() => RuleSet.Parse("not json")).Code);
    }

    [Fact]
    public void Registering_an_extension_point_registers_its_rule_definition_and_OCCURRED_AT()
    {
        var registry = new ModuleRegistry();
        ExtensionPointCatalog.Register(registry);
        Assert.Equal(new[] { "BUD.OVERRUN", "CTR.CONTRACT.SUBMIT", "FIN.PAYMENT.REQUEST", "SAL.DEPOSIT.CREATE", "SAL.DISCOUNT.APPLY", "SAL.HOLD.CREATE" },
            registry.ExtensionPoints.Select(p => p.Code).Order(StringComparer.Ordinal));
        var deposit = registry.FindExtensionPoint("sal.deposit.create")!;
        Assert.Contains(deposit.Fields, f => f.Code == ExtensionPoints.OccurredAt && f.DataType == "DATETIME");
        var def = Assert.Single(registry.RuleDefinitions, d => d.RuleCode == "BRE.SAL.DEPOSIT.CREATE");
        Assert.False(def.BlockingWhenMissing);
        Assert.Equal("SALES", def.Category);
        Assert.Throws<InvalidOperationException>(() => registry.AddExtensionPoint(deposit));
        Assert.Throws<InvalidOperationException>(() => registry.AddExtensionPoint(deposit with { Code = "bad code" }));
        Assert.Throws<InvalidOperationException>(() => registry.AddExtensionPoint(deposit with { Code = "SAL.X.Y", Fields = [new("A1", "MONEY", "x")] }));
    }

    // ------------------------------------------------------------------------------------------------------------------ engine (no database)

    /// <summary>Evaluates conditions with the real compiler + interpreter (no dictionary, no nested formulas); "FAIL" throws.</summary>
    private sealed class InMemoryConditions : IFormulaConditionEvaluator
    {
        public Task<FormulaConditionCheck> CheckAsync(string condition, IReadOnlyList<FormulaConditionVariable> variables, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task<FormulaConditionResult> EvaluateAsync(string condition, IReadOnlyList<FormulaConditionVariable> variables,
            IReadOnlyDictionary<string, object?> values, DateOnly asOf, long? legalEntityId, long? projectId, CancellationToken ct = default)
        {
            if (condition == "FAIL") throw new InvalidOperationException("boom");
            var env = new TypeEnvironment(new Dictionary<string, FType>(), new Dictionary<string, FType>());
            var c = FormulaConditionEvaluator.Compile(condition, variables, env);
            if (c.Formula is null) throw new BusinessRuleException("RULE_CONDITION_INVALID", c.ExpressionErrors[0].Message);
            var typed = new Dictionary<string, object?>(StringComparer.Ordinal);
            foreach (var v in variables)
            {
                values.TryGetValue(v.Code, out var raw);
                if (!FormulaConditionEvaluator.TryCoerce(raw, v.DataType, out var value, out var why))
                    throw new ValidationException(why!);
                typed[v.Code] = value;
            }
            try
            {
                var r = new Interpreter(typed, asOf, _ => null).Run(c.Formula);
                return Task.FromResult(new FormulaConditionResult((bool)r!, new Dictionary<string, FormulaInputValue>(), [], []));
            }
            catch (FormulaRuntimeException e) { throw new BusinessRuleException(e.Code, e.Message); }
        }
    }

    private sealed class FixedClock(DateTime utc) : IClock
    {
        public DateTime UtcNow => utc;
        public DateOnly BusinessToday => DateOnly.FromDateTime(utc.AddHours(7));
        public DateOnly ToBusinessDate(DateTime u) => DateOnly.FromDateTime(u.AddHours(7));
    }

    private static ExtensionPointDefinition Deposit()
    {
        var registry = new ModuleRegistry();
        ExtensionPointCatalog.Register(registry);
        return registry.FindExtensionPoint("SAL.DEPOSIT.CREATE")!;
    }

    private static Task<RuleSetRun> RunAsync(string ruleSetJson, Dictionary<string, object?> inputs, DateTimeOffset? at = null) =>
        new RuleEngine(null!, null!, new ModuleRegistry(), null!, new InMemoryConditions(), new FixedClock(new DateTime(2027, 1, 4, 3, 0, 0, DateTimeKind.Utc)))
            .RunAsync(Deposit(), RuleSet.Parse(ruleSetJson), inputs, new RuleEngineContext(new RuleScope(1), D, at), CancellationToken.None);

    private const string CompanyA = """
        {"rules":[{"code":"MIN_DEPOSIT","when":"AMOUNT < 50000000","then":{"type":"BLOCK","code":"SAL_DEPOSIT_BELOW_MIN","message":"Cọc tối thiểu 50 triệu."}}]}
        """;

    [Fact]
    public async Task Rules_evaluate_with_then_and_else()
    {
        Assert.Equal(RuleActionTypes.Block, (await RunAsync(CompanyA, new() { ["amount"] = 49_999_999m })).Action.Type);
        var ok = await RunAsync(CompanyA, new() { ["AMOUNT"] = 50_000_000m });
        Assert.Equal(RuleActionTypes.Allow, ok.Action.Type);
        Assert.False(ok.FailClosed);
        Assert.False(ok.Rules[0].ConditionValue);
    }

    [Fact]
    public async Task An_error_fails_closed_to_REQUIRE_APPROVAL_never_ALLOW()
    {
        // a rule that throws
        var r = await RunAsync("""{"rules":[{"code":"BROKEN","when":"FAIL","then":{"type":"ALLOW"}}]}""", new() { ["AMOUNT"] = 1m });
        Assert.Equal(RuleActionTypes.RequireApproval, r.Action.Type);
        Assert.Equal("SAL_DEPOSIT", r.Action.WorkflowCode);
        Assert.True(r.FailClosed);
        Assert.Equal("RULE_ENGINE_ERROR", r.Rules[0].ErrorCode);
        // a runtime error of the formula language (division by zero) – and a BLOCK of another rule still wins over the fail-closed approval
        var both = await RunAsync("""
            {"rules":[{"code":"DIV","when":"AMOUNT / 0 > 1","then":{"type":"ALLOW"}},
                      {"code":"MIN","when":"AMOUNT < 50000000","then":{"type":"BLOCK","code":"SAL_DEPOSIT_BELOW_MIN","message":"x"}}]}
            """, new() { ["AMOUNT"] = 1m });
        Assert.Equal(RuleActionTypes.Block, both.Action.Type);
        Assert.Equal("FORMULA_DIVIDE_BY_ZERO", both.Rules.Single(x => x.RuleCode == "DIV").ErrorCode);
        // a missing required input fails the whole set closed
        var missing = await RunAsync(CompanyA, new() { ["PRICE"] = 1m });
        Assert.True(missing.FailClosed);
        Assert.Equal(RuleActionTypes.RequireApproval, missing.Action.Type);
        Assert.All(missing.Rules, x => Assert.Equal("RULE_INPUT_MISSING", x.ErrorCode));
        // an input of the wrong type
        var wrongType = await RunAsync(CompanyA, new() { ["AMOUNT"] = "năm mươi triệu" });
        Assert.Equal(RuleActionTypes.RequireApproval, wrongType.Action.Type);
        Assert.True(wrongType.FailClosed);
    }

    [Fact]
    public async Task OCCURRED_AT_defaults_to_now_and_drives_ISBUSINESSHOURS()
    {
        const string companyC = """
            {"rules":[{"code":"OFF_HOURS","when":"NOT(ISBUSINESSHOURS(OCCURRED_AT))","then":{"type":"REQUIRE_APPROVAL","workflowCode":"SAL_DEPOSIT"}}]}
            """;
        // the clock says Monday 03:00 UTC = 10:00 in Vietnam
        Assert.Equal(RuleActionTypes.Allow, (await RunAsync(companyC, new() { ["AMOUNT"] = 1m })).Action.Type);
        var evening = await RunAsync(companyC, new() { ["AMOUNT"] = 1m }, new DateTimeOffset(2027, 1, 4, 18, 0, 0, TimeSpan.FromHours(7)));
        Assert.Equal(RuleActionTypes.RequireApproval, evening.Action.Type);
        Assert.Equal("2027-01-04T18:00:00+07:00", Assert.IsType<DateTimeOffset>(evening.Inputs["OCCURRED_AT"]).ToString("yyyy-MM-dd'T'HH:mm:sszzz"));
    }

    // ------------------------------------------------------------------------------------------------------------------ acyclic

    [Fact]
    public void A_cycle_reachable_from_the_formulas_a_condition_calls_is_found()
    {
        static Dictionary<string, HashSet<string>> G(params (string From, string To)[] edges)
        {
            var g = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            foreach (var (f, t) in edges)
            {
                if (!g.TryGetValue(f, out var s)) g[f] = s = new HashSet<string>(StringComparer.Ordinal);
                s.Add(t);
            }
            return g;
        }
        Assert.Null(FormulaStore.FindReachableCycle(G(("A", "B"), ("B", "C"), ("A", "C")), ["A"]));
        Assert.Equal(new[] { "B", "C", "B" }, FormulaStore.FindReachableCycle(G(("A", "B"), ("B", "C"), ("C", "B")), ["A"]));
        Assert.NotNull(FormulaStore.FindReachableCycle(G(("X", "X")), ["X"]));
        Assert.Null(FormulaStore.FindReachableCycle(G(("C", "D"), ("D", "C")), ["A"]));   // a cycle elsewhere does not concern this rule
    }

    // ------------------------------------------------------------------------------------------------------------------ ISBUSINESSHOURS

    [Theory]
    [InlineData("2027-01-04T08:00:00+07:00", true)]    // Monday opening
    [InlineData("2027-01-04T07:59:59+07:00", false)]
    [InlineData("2027-01-04T17:29:59+07:00", true)]
    [InlineData("2027-01-04T17:30:00+07:00", false)]   // closing is exclusive
    [InlineData("2027-01-08T12:00:00+07:00", true)]    // Friday
    [InlineData("2027-01-09T10:00:00+07:00", false)]   // Saturday
    [InlineData("2027-01-10T10:00:00+07:00", false)]   // Sunday
    [InlineData("2027-01-04T01:00:00Z", true)]         // 08:00 in Vietnam
    [InlineData("2027-01-04T00:59:00Z", false)]
    [InlineData("2027-01-08T10:31:00Z", false)]        // Friday 17:31 in Vietnam
    [InlineData("2027-01-03T17:00:00Z", false)]        // Sunday in UTC = Monday 00:00 in Vietnam: before opening
    public void Business_hours_are_Monday_to_Friday_08_00_to_17_30_in_Vietnam(string instant, bool expected)
    {
        Assert.True(BusinessHours.TryParseInstant(instant, out var i));
        Assert.Equal(expected, BusinessHours.IsWithin(i));
    }

    private static object? Formula(string expr, Dictionary<string, object?>? values = null, Dictionary<string, FType>? types = null)
    {
        var r = FormulaCompiler.Compile("T", 1, 1, expr, null, FType.Boolean, null, null,
            new TypeEnvironment(types ?? new Dictionary<string, FType>(), new Dictionary<string, FType>()));
        Assert.True(r.Ok, string.Join("; ", r.ExpressionErrors.Select(e => e.Message)));
        return new Interpreter(values ?? new Dictionary<string, object?>(), D, _ => null).Run(r.Formula!);
    }

    [Fact]
    public void ISBUSINESSHOURS_is_a_formula_function_with_configurable_hours()
    {
        Assert.Equal(true, Formula("ISBUSINESSHOURS(\"2027-01-04T09:00:00\")"));            // no offset = Vietnam local time
        Assert.Equal(false, Formula("NOT ISBUSINESSHOURS(\"2027-01-04T09:00:00+07:00\")"));
        Assert.Equal(false, Formula("ISBUSINESSHOURS(\"2027-01-04T07:30:00+07:00\")"));
        Assert.Equal(true, Formula("ISBUSINESSHOURS(\"2027-01-04T07:30:00+07:00\", \"07:00\", \"16:00\")"));
        Assert.Equal(false, Formula("ISBUSINESSHOURS(\"2027-01-04T16:00:00+07:00\", \"07:00\", \"16:00\")"));
        Assert.Equal(true, Formula("ISBUSINESSHOURS(T)", new() { ["T"] = "2027-01-05T10:00:00+07:00" }, new() { ["T"] = FType.String }));

        var typeError = FormulaCompiler.Compile("T", 1, 1, "ISBUSINESSHOURS(1)", null, FType.Boolean, null, null,
            new TypeEnvironment(new Dictionary<string, FType>(), new Dictionary<string, FType>()));
        Assert.Equal("FORMULA_TYPE_MISMATCH", Assert.Single(typeError.ExpressionErrors).Code);
        Assert.Throws<FormulaRuntimeException>(() => Formula("ISBUSINESSHOURS(\"hôm nay\")"));
        Assert.Throws<FormulaRuntimeException>(() => Formula("ISBUSINESSHOURS(\"2027-01-04T09:00:00\", \"17:00\", \"08:00\")"));
        Assert.Contains(FormulaFunctions.All, f => f.Name == "ISBUSINESSHOURS");
        Assert.True(FormulaNames.IsReserved("ISBUSINESSHOURS"));
    }

    [Fact]
    public void A_DATETIME_input_is_normalised_to_Vietnam_time()
    {
        Assert.True(FormulaConditionEvaluator.TryCoerce(new DateTime(2027, 1, 4, 1, 0, 0, DateTimeKind.Utc), "DATETIME", out var v, out _));
        Assert.Equal("2027-01-04T08:00:00+07:00", v);
        Assert.True(FormulaConditionEvaluator.TryCoerce("2027-01-04T01:00:00Z", "DATETIME", out v, out _));
        Assert.Equal("2027-01-04T08:00:00+07:00", v);
        Assert.False(FormulaConditionEvaluator.TryCoerce(12m, "DATETIME", out _, out _));
    }
}
