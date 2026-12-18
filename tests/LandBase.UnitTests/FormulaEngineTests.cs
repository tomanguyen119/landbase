using LandBase.Platform.Formulas;
using LandBase.Platform.Formulas.Engine;

namespace LandBase.UnitTests;

/// <summary>ADR-091: hand-written tokenizer / parser / type checker / interpreter of the dynamic formula engine (no eval, decimal arithmetic).</summary>
public sealed class FormulaEngineTests
{
    private static readonly DateOnly Today = new(2026, 12, 18);

    private sealed class Ctx
    {
        public Dictionary<string, FType> Types { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, object?> Values { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, CompiledFormula> Formulas { get; } = new(StringComparer.Ordinal);

        public Ctx Var(string code, FType type, object? value = null)
        {
            Types[code] = type;
            Values[code] = value;
            return this;
        }

        public TypeEnvironment Env => new(Types, Formulas.ToDictionary(kv => kv.Key, kv => kv.Value.ResultType, StringComparer.Ordinal));

        public CompiledFormula Compile(string code, string expr, FType result = FType.Decimal, int? decimals = null, string rounding = "HALF_UP",
            string? condition = null)
        {
            var r = FormulaCompiler.Compile(code, 1, 1, expr, condition, result, decimals, rounding, Env);
            Assert.True(r.Ok, string.Join("; ", r.ExpressionErrors.Concat(r.ConditionErrors).Select(e => $"{e.Code} {e.Message} @{e.Position}")));
            return r.Formula!;
        }

        public Ctx Add(string code, string expr, FType result = FType.Decimal, int? decimals = null, string? condition = null)
        {
            Formulas[code] = Compile(code, expr, result, decimals, condition: condition);
            return this;
        }

        public Interpreter Interpreter(FormulaLimits? limits = null) => new(Values, Today, c => Formulas.GetValueOrDefault(c), limits);

        public object? Run(string expr, FType result = FType.Decimal, int? decimals = null, string rounding = "HALF_UP") =>
            Interpreter().Run(Compile("T", expr, result, decimals, rounding));

        public FormulaRuntimeException Fails(string expr, FType result = FType.Decimal, FormulaLimits? limits = null) =>
            Assert.Throws<FormulaRuntimeException>(() => Interpreter(limits).Run(Compile("T", expr, result)));
    }

    private static object? Run(string expr, FType result = FType.Decimal) => new Ctx().Run(expr, result);

    private static IReadOnlyList<FormulaDiagnostic> Errors(string expr, Ctx? c = null, FType result = FType.Decimal, string? condition = null)
    {
        var r = FormulaCompiler.Compile("T", 1, 1, expr, condition, result, null, null, (c ?? new Ctx()).Env);
        return r.ExpressionErrors.Concat(r.ConditionErrors).ToList();
    }

    // ------------------------------------------------------------------------------------------------------------ arithmetic & precedence

    [Theory]
    [InlineData("1 + 2 * 3", "7")]
    [InlineData("(1 + 2) * 3", "9")]
    [InlineData("10 - 4 - 3", "3")]
    [InlineData("100 / 4 / 5", "5")]
    [InlineData("-2 * 3", "-6")]
    [InlineData("- (2 + 3)", "-5")]
    [InlineData("2 × 3 ÷ 4", "1.5")]
    [InlineData("5 − 7", "-2")]
    [InlineData("10%", "0.1")]
    [InlineData("200 * 10%", "20.0")]
    [InlineData("+5", "5")]
    [InlineData("1 + 2 * 3 - 4 / 2", "5")]
    [InlineData("0.1 + 0.2", "0.3")]
    public void Arithmetic_follows_precedence_with_exact_decimals(string expr, string expected) =>
        Assert.Equal(expected, FTypes.Display(Run(expr)));

    [Fact]
    public void Decimal_arithmetic_has_no_floating_point_error()
    {
        Assert.Equal(0.3m, Run("0.1 + 0.2"));
        Assert.Equal(1m / 3m, Run("1 / 3"));
        Assert.Equal(3_240_000_000m, Run("3000000000 + (3000000000 - 600000000) * 10%"));
    }

    [Fact]
    public void Owner_examples_compute_as_illustrated()
    {
        var c = new Ctx().Var("GIA_BAN", FType.Decimal, 3_000_000_000m).Var("GIA_DAT_DUOC_TRU", FType.Decimal, 600_000_000m).Var("THUE_SUAT", FType.Decimal, 0.1m);
        Assert.Equal(240_000_000m, c.Run("(GIA_BAN - GIA_DAT_DUOC_TRU) * THUE_SUAT"));
        c.Var("GIA_VON", FType.Decimal, 800m).Var("BIEN_LOI_NHUAN", FType.Decimal, 0.2m);
        Assert.Equal(1000m, c.Run("GIA_VON / (1 - BIEN_LOI_NHUAN)"));
        c.Var("DIEN_TICH", FType.Decimal, 100m).Var("GIA_DAT", FType.Decimal, 10_000_000m).Var("TY_LE_TINH", FType.Decimal, 1m)
            .Var("KHOAN_DUOC_KHAU_TRU", FType.Decimal, 50_000_000m).Var("MUC_MIEN_GIAM", FType.Decimal, 0m);
        Assert.Equal(950_000_000m, c.Run("DIEN_TICH × GIA_DAT × TY_LE_TINH − KHOAN_DUOC_KHAU_TRU − MUC_MIEN_GIAM"));
    }

    [Fact]
    public void Every_formula_sample_is_only_an_illustration_with_a_disclaimer()
    {
        Assert.NotEmpty(FormulaSamples.All);
        Assert.Contains("minh họa", FormulaSamples.Disclaimer);
        Assert.All(FormulaSamples.All, s => Assert.Contains("minh họa", s.Name));
        Assert.Contains("Điều 8 Nghị định 181/2025/NĐ-CP", FormulaSamples.All.Single(s => s.Code == "VAT_BDS").Note);
        Assert.Contains(FormulaSamples.All, s => s.GroupCode == FormulaGroups.PriceByPaymentMethod);
        Assert.All(FormulaSamples.All, s => Assert.True(FormulaGroups.IsValid(s.GroupCode)));
    }

    // ------------------------------------------------------------------------------------------------------------ comparisons, logic, IF

    [Theory]
    [InlineData("1 < 2", true)]
    [InlineData("2 <= 2", true)]
    [InlineData("3 > 4", false)]
    [InlineData("3 >= 4", false)]
    [InlineData("1 = 1.0", true)]
    [InlineData("1 <> 2", true)]
    [InlineData("1 != 2", true)]
    [InlineData("1 == 1", true)]
    [InlineData("TRUE AND FALSE", false)]
    [InlineData("TRUE OR FALSE", true)]
    [InlineData("NOT FALSE", true)]
    [InlineData("AND(TRUE, TRUE, FALSE)", false)]
    [InlineData("OR(FALSE, FALSE, TRUE)", true)]
    [InlineData("NOT(1 > 2)", true)]
    [InlineData("1 < 2 AND 2 < 3 OR FALSE", true)]
    [InlineData("FALSE OR TRUE AND FALSE", false)]
    [InlineData("1 ≤ 2 && 3 ≥ 3", true)]
    [InlineData("\"ODT\" = 'ODT'", true)]
    [InlineData("#2026-01-01# < #2026-02-01#", true)]
    [InlineData("IN(\"ONT\", \"ODT\", \"ONT\")", true)]
    [InlineData("IN(5, 1, 2, 3)", false)]
    public void Comparisons_and_logic(string expr, bool expected) => Assert.Equal(expected, Run(expr, FType.Boolean));

    [Fact]
    public void Nested_if_selects_by_land_type_locality_term_and_product_type()
    {
        var c = new Ctx().Var("LOAI_DAT", FType.String, "ONT").Var("DIA_PHUONG", FType.String, "HN").Var("THOI_HAN", FType.Integer, 50m)
            .Var("LOAI_SP", FType.String, "VILLA");
        const string expr = "IF(LOAI_DAT = \"ODT\", 1, IF(AND(LOAI_DAT = \"ONT\", DIA_PHUONG = \"HN\"), IF(THOI_HAN >= 50, 2, 3), IF(IN(LOAI_SP, \"VILLA\"), 4, 5)))";
        Assert.Equal(2m, c.Run(expr));
        c.Values["THOI_HAN"] = 20m;
        Assert.Equal(3m, c.Run(expr));
        c.Values["DIA_PHUONG"] = "HCM";
        Assert.Equal(4m, c.Run(expr));
        c.Values["LOAI_DAT"] = "ODT";
        Assert.Equal(1m, c.Run(expr));
    }

    [Fact]
    public void If_is_lazy_so_the_branch_not_taken_cannot_fail()
    {
        Assert.Equal(0m, Run("IF(TRUE, 0, 1 / 0)"));
        Assert.Equal(false, Run("FALSE AND 1 / 0 > 1", FType.Boolean));
        Assert.Equal(true, Run("TRUE OR 1 / 0 > 1", FType.Boolean));
    }

    // ------------------------------------------------------------------------------------------------------------ functions & rounding

    [Theory]
    [InlineData("MIN(3, 1.5, 2)", "1.5")]
    [InlineData("MAX(3, 1.5, 2)", "3")]
    [InlineData("ABS(-4.2)", "4.2")]
    [InlineData("ROUND(2.5)", "3")]
    [InlineData("ROUND(-2.5)", "-3")]
    [InlineData("ROUND(1.2345, 2)", "1.23")]
    [InlineData("ROUND(1.235, 2)", "1.24")]
    [InlineData("ROUND(1234567, -3)", "1235000")]
    [InlineData("ROUNDDOWN(1.239, 2)", "1.23")]
    [InlineData("ROUNDUP(1.231, 2)", "1.24")]
    [InlineData("ROUNDUP(-1.231, 2)", "-1.24")]
    [InlineData("CEILING(4.1)", "5")]
    [InlineData("CEILING(1234, 1000)", "2000")]
    [InlineData("FLOOR(4.9)", "4")]
    [InlineData("FLOOR(1999, 1000)", "1000")]
    [InlineData("COALESCE(5, 6)", "5")]
    [InlineData("DAYS(#2026-03-01#, #2026-02-01#)", "28")]
    [InlineData("YEAR(#2026-03-01#) * 100 + MONTH(#2026-03-01#)", "202603")]
    [InlineData("DAY(DATE(2024, 2, 29))", "29")]
    public void Built_in_functions(string expr, string expected) =>
        Assert.Equal(expected, FTypes.Display(Run(expr)));

    [Fact]
    public void Date_arithmetic_and_as_of_date()
    {
        Assert.Equal(new DateOnly(2026, 1, 31), Run("#2026-01-01# + 30", FType.Date));
        Assert.Equal(new DateOnly(2026, 2, 28), Run("EDATE(#2026-01-31#, 1)", FType.Date));
        Assert.Equal(31m, Run("#2026-02-01# - #2026-01-01#", FType.Integer));
        Assert.Equal(Today, Run("AS_OF_DATE", FType.Date));
        Assert.Equal(new DateOnly(2026, 1, 1), Run("MIN(#2026-05-01#, #2026-01-01#)", FType.Date));
    }

    [Fact]
    public void Result_rounding_is_explicit_per_version()
    {
        var c = new Ctx();
        Assert.Equal(1m / 3m, c.Run("1 / 3"));
        Assert.Equal(0.33m, c.Run("1 / 3", decimals: 2));
        Assert.Equal(0.67m, c.Run("2 / 3", decimals: 2));
        Assert.Equal(0.66m, c.Run("2 / 3", decimals: 2, rounding: "DOWN"));
        Assert.Equal(0.12m, c.Run("0.125", decimals: 2, rounding: "HALF_EVEN"));
        Assert.Equal(0.13m, c.Run("0.125", decimals: 2, rounding: "HALF_UP"));
        Assert.Equal(0.13m, c.Run("0.121", decimals: 2, rounding: "UP"));
        Assert.Equal(1_235_000m, c.Run("1234567.89", decimals: -3));
        Assert.Equal(3m, c.Run("10 / 4", FType.Integer, decimals: 0));   // DECIMAL fits INTEGER only when rounded to 0 decimals
        Assert.Equal(-1m, FormulaRounding.Round(-0.5m, 0, "HALF_UP"));
    }

    [Fact]
    public void Default_rounding_of_a_money_result_is_up_toward_plus_infinity_and_away_from_zero_for_negatives()
    {
        // owner's decision 18/12/2026 (ADR-092): VND money is rounded up when the version declares digits but no mode
        var c = new Ctx();
        var r = FormulaCompiler.Compile("T", 1, 1, "1234567.01", null, FType.Decimal, -3, null, c.Env);
        Assert.Equal("UP", r.Formula!.RoundingMode);
        Assert.Equal(1_235_000m, c.Interpreter().Run(r.Formula));
        Assert.Equal(1_234_001m, c.Interpreter().Run(FormulaCompiler.Compile("T", 1, 1, "1234000.0001", null, FType.Decimal, 0, " ", c.Env).Formula!));
        Assert.Equal(-1_235_000m, c.Interpreter().Run(FormulaCompiler.Compile("T", 1, 1, "-1234000.5", null, FType.Decimal, -3, null, c.Env).Formula!));
        Assert.Equal(1_234_000m, FormulaRounding.Round(1_234_000m, -3, FormulaRounding.DefaultMode));   // exact amounts stay as they are
        // explicit functions are unchanged: ROUND half-up, ROUNDUP away from zero, ROUNDDOWN toward zero
        Assert.Equal(1_234_000m, c.Run("ROUND(1234499, -3)"));
        Assert.Equal(1_235_000m, c.Run("ROUNDUP(1234001, -3)"));
        Assert.Equal(-1_235_000m, c.Run("ROUNDUP(-1234001, -3)"));
        Assert.Equal(1_234_000m, c.Run("ROUNDDOWN(1234999, -3)"));
        Assert.Equal(-1_234_000m, c.Run("ROUNDDOWN(-1234999, -3)"));
        // no digits declared ⇒ no hidden rounding
        Assert.Equal(1m / 3m, c.Interpreter().Run(FormulaCompiler.Compile("T", 1, 1, "1 / 3", null, FType.Decimal, null, null, c.Env).Formula!));
    }

    // ------------------------------------------------------------------------------------------------------------ types & static errors

    [Fact]
    public void Undeclared_variables_are_reported_with_their_position()
    {
        var c = new Ctx().Var("GIA_BAN", FType.Decimal);
        var e = Errors("GIA_BAN * THUE_SUAT + PHI", c);
        Assert.Equal(2, e.Count);
        Assert.All(e, x => Assert.Equal("FORMULA_UNDECLARED_VARIABLE", x.Code));
        Assert.Equal((10, 9), (e[0].Position, e[0].Length));
        Assert.Equal((22, 3), (e[1].Position, e[1].Length));
    }

    [Theory]
    [InlineData("1 +", "FORMULA_SYNTAX")]
    [InlineData("(1 + 2", "FORMULA_SYNTAX")]
    [InlineData("1 2", "FORMULA_SYNTAX")]
    [InlineData("1 < 2 < 3", "FORMULA_SYNTAX")]
    [InlineData("\"abc", "FORMULA_UNTERMINATED_STRING")]
    [InlineData("1 ^ 2", "FORMULA_BAD_CHARACTER")]
    [InlineData("1.2.3", "FORMULA_BAD_NUMBER")]
    [InlineData("12abc", "FORMULA_BAD_NUMBER")]
    [InlineData("#2026-13-01#", "FORMULA_BAD_DATE")]
    [InlineData("GIÁ + 1", "FORMULA_BAD_CHARACTER")]
    [InlineData("", "FORMULA_EMPTY")]
    [InlineData("SQRT(4)", "FORMULA_UNKNOWN_FUNCTION")]
    [InlineData("EVAL(\"1\")", "FORMULA_UNKNOWN_FUNCTION")]
    [InlineData("IF(TRUE, 1)", "FORMULA_ARGUMENT_COUNT")]
    [InlineData("ROUND(1, 2, 3)", "FORMULA_ARGUMENT_COUNT")]
    [InlineData("\"a\" + 1", "FORMULA_TYPE_MISMATCH")]
    [InlineData("IF(1, 2, 3)", "FORMULA_TYPE_MISMATCH")]
    [InlineData("IF(TRUE, 1, \"x\")", "FORMULA_TYPE_MISMATCH")]
    [InlineData("1 AND TRUE", "FORMULA_TYPE_MISMATCH")]
    [InlineData("\"a\" < 1", "FORMULA_TYPE_MISMATCH")]
    [InlineData("ROUND(1.5, 0.5)", "FORMULA_TYPE_MISMATCH")]
    [InlineData("FORMULA(\"KHONG_CO\")", "FORMULA_UNKNOWN_REFERENCE")]
    [InlineData("FORMULA(GIA)", "FORMULA_REFERENCE_LITERAL")]
    [InlineData("\"text\"", "FORMULA_RESULT_TYPE_MISMATCH")]
    public void Static_errors_are_caught_before_running(string expr, string code) =>
        Assert.Contains(Errors(expr), e => e.Code == code);

    [Fact]
    public void Condition_must_be_boolean_and_result_type_must_match()
    {
        Assert.Contains(Errors("1", condition: "2"), e => e.Code == "FORMULA_CONDITION_NOT_BOOLEAN");
        Assert.Contains(Errors("1 / 2", result: FType.Integer), e => e.Code == "FORMULA_RESULT_TYPE_MISMATCH");
        Assert.Empty(Errors("1 + 2", result: FType.Integer));
        Assert.Empty(Errors("1 + 2", result: FType.Decimal));
        Assert.Contains(Errors("1", result: FType.Boolean), e => e.Code == "FORMULA_RESULT_TYPE_MISMATCH");
    }

    [Fact]
    public void Names_are_case_insensitive_and_keywords_are_reserved()
    {
        var c = new Ctx().Var("GIA", FType.Decimal, 5m);
        Assert.Equal(10m, c.Run("gia * 2"));
        Assert.Equal(1m, c.Run("if(gia > 1, 1, 0)"));
        Assert.True(FormulaNames.IsReserved("IF"));
        Assert.True(FormulaNames.IsReserved("AND"));
        Assert.True(FormulaNames.IsReserved("AS_OF_DATE"));
        Assert.False(FormulaNames.IsReserved("GIA_BAN"));
        Assert.True(FormulaNames.IsValidCode("GIA_BAN"));
        Assert.False(FormulaNames.IsValidCode("gia_ban"));
        Assert.False(FormulaNames.IsValidCode("1GIA"));
    }

    [Fact]
    public void Strings_compare_by_value_and_allow_conditions_on_enum_like_variables()
    {
        var c = new Ctx().Var("PTTT", FType.String, "FAST");
        Assert.Equal(true, c.Run("PTTT = \"FAST\"", FType.Boolean));
        Assert.Equal("FAST", c.Run("PTTT", FType.String));
        Assert.Equal(true, c.Run("IN(PTTT, 'STANDARD', 'FAST')", FType.Boolean));
    }

    // ------------------------------------------------------------------------------------------------------------ runtime errors

    [Fact]
    public void Division_by_zero_is_a_clear_error_with_position()
    {
        var c = new Ctx().Var("BIEN", FType.Decimal, 1m);
        var e = c.Fails("100 / (1 - BIEN)");
        Assert.Equal("FORMULA_DIVIDE_BY_ZERO", e.Code);
        Assert.Equal(7, e.Position);   // the divisor inside the parentheses
        Assert.Equal("T", e.FormulaCode);
    }

    [Fact]
    public void Empty_values_fail_unless_handled_with_coalesce_or_isblank()
    {
        var c = new Ctx().Var("MIEN_GIAM", FType.Decimal, null);
        Assert.Equal("FORMULA_NULL_VALUE", c.Fails("100 - MIEN_GIAM").Code);
        Assert.Equal(100m, c.Run("100 - COALESCE(MIEN_GIAM, 0)"));
        Assert.Equal(1m, c.Run("IF(ISBLANK(MIEN_GIAM), 1, 2)"));
    }

    [Fact]
    public void Overflow_and_invalid_arguments_fail_cleanly()
    {
        Assert.Equal("FORMULA_OVERFLOW", new Ctx().Fails("79228162514264337593543950335 * 10").Code);
        Assert.Equal("FORMULA_INVALID_ARGUMENT", new Ctx().Fails("CEILING(5, 0)").Code);
        Assert.Equal("FORMULA_INVALID_ARGUMENT", new Ctx().Fails("ROUND(1, 20)").Code);
        Assert.Equal("FORMULA_INVALID_ARGUMENT", new Ctx().Fails("DATE(2026, 2, 30)", FType.Date).Code);
        Assert.Equal("FORMULA_DATE_OUT_OF_RANGE", new Ctx().Fails("#9999-12-31# + 1", FType.Date).Code);
    }

    // ------------------------------------------------------------------------------------------------------------ nested formulas & cycles

    [Fact]
    public void Nested_formula_calls_use_the_callee_rounding_and_appear_in_the_trace()
    {
        var c = new Ctx().Var("GIA_BAN", FType.Decimal, 3_000_000_000m).Var("GIA_DAT", FType.Decimal, 600_000_123m).Var("THUE_SUAT", FType.Decimal, 0.1m)
            .Add("GIA_DAT_DUOC_TRU", "GIA_DAT", decimals: -3);
        c.Add("VAT", "(GIA_BAN - FORMULA(\"GIA_DAT_DUOC_TRU\")) * THUE_SUAT");
        var i = c.Interpreter();
        var v = i.Run(c.Formulas["VAT"]);
        Assert.Equal((3_000_000_000m - 600_000_000m) * 0.1m, v);
        Assert.Contains(i.Trace, s => s.Kind == "FORMULA" && s.Value == "600000000" && s.Depth == 0);
        Assert.Contains(i.Trace, s => s.Kind == "VARIABLE" && s.FormulaCode == "GIA_DAT_DUOC_TRU" && s.Depth == 1);
        Assert.Equal("RESULT", i.Trace[^1].Kind);
    }

    [Fact]
    public void Nested_condition_not_met_and_missing_callee_are_errors()
    {
        var c = new Ctx().Var("X", FType.Decimal, 1m);
        c.Add("A", "10", condition: "X > 5");
        c.Add("B", "FORMULA(\"A\") + 1");
        Assert.Equal("FORMULA_NOT_APPLICABLE", Assert.Throws<FormulaRuntimeException>(() => c.Interpreter().Run(c.Formulas["B"])).Code);
        c.Add("C", "FORMULA(\"A\") * 2");
        var resolveNothing = new Interpreter(c.Values, Today, _ => null);
        Assert.Equal("FORMULA_NOT_CONFIGURED", Assert.Throws<FormulaRuntimeException>(() => resolveNothing.Run(c.Formulas["C"])).Code);
    }

    [Fact]
    public void A_formula_cannot_reference_itself_and_runtime_cycles_are_detected()
    {
        var c = new Ctx();
        c.Formulas["A"] = c.Compile("A", "1");                         // placeholder so the type checker knows A
        Assert.Empty(Errors("FORMULA(\"A\") + 1", c));                 // another formula may call A
        var self = FormulaCompiler.Compile("A", 1, 1, "FORMULA(\"A\") + 1", null, FType.Decimal, null, null, c.Env);
        Assert.Contains(self.ExpressionErrors, e => e.Code == "FORMULA_CYCLE");

        // A → B → A, built behind the checker's back: the interpreter stops it.
        c.Formulas["B"] = c.Compile("B", "1");
        c.Formulas["A"] = c.Compile("A", "FORMULA(\"B\") + 1");
        c.Formulas["B"] = c.Compile("B", "FORMULA(\"A\") + 1");
        var e = Assert.Throws<FormulaRuntimeException>(() => c.Interpreter().Run(c.Formulas["A"]));
        Assert.Equal("FORMULA_CYCLE", e.Code);
        Assert.Contains("A → B → A", e.Message);
    }

    [Fact]
    public void Graph_cycle_detection_finds_the_path()
    {
        var g = new Dictionary<string, HashSet<string>>
        {
            ["A"] = ["B"], ["B"] = ["C"], ["C"] = ["A"], ["D"] = ["A"],
        };
        Assert.Equal(["A", "B", "C", "A"], FormulaStore.FindPath(g, "A"));
        Assert.Null(FormulaStore.FindPath(new Dictionary<string, HashSet<string>> { ["A"] = ["B"], ["B"] = ["C"] }, "A"));
    }

    [Fact]
    public void Call_depth_is_limited()
    {
        var c = new Ctx();
        c.Add("F0", "1");
        for (var i = 1; i <= 9; i++) c.Add($"F{i}", $"FORMULA(\"F{i - 1}\") + 1");
        Assert.Equal(8m, c.Interpreter().Run(c.Formulas["F7"]));   // 8 formulas on the call stack
        Assert.Equal("FORMULA_CALL_DEPTH", Assert.Throws<FormulaRuntimeException>(() => c.Interpreter().Run(c.Formulas["F8"])).Code);
    }

    // ------------------------------------------------------------------------------------------------------------ limits

    [Fact]
    public void Size_depth_and_step_limits_are_enforced()
    {
        Assert.Contains(FormulaParser.Parse(new string('1', 10) + new string(' ', 4000)).Errors, e => e.Code == "FORMULA_TOO_LONG");
        Assert.Contains(FormulaParser.Parse(new string('(', 40) + "1" + new string(')', 40)).Errors, e => e.Code == "FORMULA_TOO_DEEP");
        Assert.Contains(FormulaParser.Parse(string.Join(" + ", Enumerable.Repeat("1", 400))).Errors, e => e.Code == "FORMULA_TOO_COMPLEX");
        Assert.Contains(FormulaParser.Parse(string.Join(" + ", Enumerable.Repeat("1", 40)), new FormulaLimits(MaxNodes: 20)).Errors,
            e => e.Code == "FORMULA_TOO_COMPLEX");

        var c = new Ctx();
        var expr = string.Join(" + ", Enumerable.Repeat("1", 100));
        Assert.Equal(100m, c.Run(expr));
        Assert.Equal("FORMULA_STEP_BUDGET", c.Fails(expr, limits: new FormulaLimits(MaxSteps: 50)).Code);
    }

    [Fact]
    public void Trace_records_variables_operations_and_functions_and_is_capped()
    {
        var c = new Ctx().Var("A", FType.Decimal, 2m).Var("B", FType.Decimal, 3m);
        var i = c.Interpreter();
        i.Run(c.Compile("T", "ROUND(A * B + 1, 0)"));
        Assert.Equal(["VARIABLE", "VARIABLE", "OPERATION", "OPERATION", "FUNCTION", "RESULT"], i.Trace.Select(s => s.Kind).ToArray());
        Assert.Equal(("A * B", "6"), (i.Trace[2].Text, i.Trace[2].Value));
        Assert.Equal("ROUND(A * B + 1, 0)", i.Trace[4].Text);

        var capped = c.Interpreter(new FormulaLimits(MaxTraceSteps: 3));
        capped.Run(c.Compile("T", "A + B + A + B"));
        Assert.True(capped.TraceTruncated);
        Assert.Equal(3, capped.Trace.Count);
    }

    [Fact]
    public void Input_coercion_checks_types()
    {
        Assert.True(FTypes.TryCoerce("12.5", FType.Decimal, out var d, out _));
        Assert.Equal(12.5m, d);
        Assert.False(FTypes.TryCoerce("12.5", FType.Integer, out _, out _));
        Assert.True(FTypes.TryCoerce(12, FType.Integer, out var i, out _));
        Assert.Equal(12m, i);
        Assert.True(FTypes.TryCoerce("2026-02-01", FType.Date, out var dt, out _));
        Assert.Equal(new DateOnly(2026, 2, 1), dt);
        Assert.False(FTypes.TryCoerce("01/02/2026", FType.Date, out _, out _));
        Assert.True(FTypes.TryCoerce("true", FType.Boolean, out var b, out _));
        Assert.Equal(true, b);
        Assert.False(FTypes.TryCoerce(5m, FType.String, out _, out _));
        Assert.False(FTypes.TryCoerce("abc", FType.Decimal, out _, out _));
    }

    [Fact]
    public void The_engine_assembly_has_no_dynamic_code_execution()
    {
        var asm = typeof(Interpreter).Assembly;
        var refs = asm.GetReferencedAssemblies().Select(a => a.Name!).ToList();
        Assert.DoesNotContain(refs, r => r.Contains("CodeAnalysis", StringComparison.Ordinal) || r.Contains("Scripting", StringComparison.Ordinal)
                                         || r == "System.Linq.Expressions" || r.Contains("Jint", StringComparison.Ordinal));
    }
}
