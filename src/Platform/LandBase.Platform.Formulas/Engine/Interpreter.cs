using System.Diagnostics;
using LandBase.Platform.Abstractions;

namespace LandBase.Platform.Formulas.Engine;

/// <summary>A formula version ready to run: parsed and type-checked expression and application condition, result type and rounding.</summary>
public sealed record CompiledFormula(string Code, long VersionId, int VersionNo, string Expression, Node Ast, string? ConditionText, Node? Condition,
    FType ResultType, int? Decimals, string RoundingMode);

public sealed record CompileResult(CompiledFormula? Formula, IReadOnlyList<FormulaDiagnostic> ExpressionErrors, IReadOnlyList<FormulaDiagnostic> ConditionErrors,
    IReadOnlySet<string> Variables, IReadOnlySet<string> Formulas, FType? ExpressionType)
{
    public bool Ok => Formula is not null;
}

public static class FormulaCompiler
{
    /// <summary>Parses and checks expression + optional condition. The expression type must fit the declared result type: DECIMAL takes INTEGER;
    /// INTEGER takes DECIMAL only when the result is rounded to 0 decimals.</summary>
    public static CompileResult Compile(string code, long versionId, int versionNo, string? expression, string? condition, FType resultType, int? decimals,
        string? roundingMode, TypeEnvironment env, FormulaLimits? limits = null)
    {
        limits ??= FormulaLimits.Default;
        var vars = new HashSet<string>(StringComparer.Ordinal);
        var refs = new HashSet<string>(StringComparer.Ordinal);
        var exprErrors = new List<FormulaDiagnostic>();
        var condErrors = new List<FormulaDiagnostic>();

        var parsed = FormulaParser.Parse(expression, limits);
        FType? exprType = null;
        if (parsed.Ast is null) exprErrors.AddRange(parsed.Errors);
        else
        {
            var chk = TypeChecker.Check(parsed.Ast, env);
            exprErrors.AddRange(chk.Errors);
            vars.UnionWith(chk.Variables);
            refs.UnionWith(chk.Formulas);
            exprType = chk.Type;
            if (exprType is { } t && !Fits(t, resultType, decimals))
                exprErrors.Add(new FormulaDiagnostic("FORMULA_RESULT_TYPE_MISMATCH",
                    $"Biểu thức trả về {FTypes.Code(t)} nhưng công thức khai báo kết quả {FTypes.Code(resultType)}" +
                    (resultType == FType.Integer ? " (làm tròn 0 chữ số thập phân để nhận số nguyên)." : "."), 0, (expression ?? "").Length));
        }

        Node? condAst = null;
        if (!string.IsNullOrWhiteSpace(condition))
        {
            var pc = FormulaParser.Parse(condition, limits);
            if (pc.Ast is null) condErrors.AddRange(pc.Errors);
            else
            {
                var chk = TypeChecker.Check(pc.Ast, env);
                condErrors.AddRange(chk.Errors);
                vars.UnionWith(chk.Variables);
                refs.UnionWith(chk.Formulas);
                if (chk.Type is { } ct && ct != FType.Boolean)
                    condErrors.Add(new FormulaDiagnostic("FORMULA_CONDITION_NOT_BOOLEAN", "Điều kiện áp dụng phải trả về đúng/sai.", 0, condition.Length));
                condAst = pc.Ast;
            }
        }
        if (refs.Contains(code))
            exprErrors.Add(new FormulaDiagnostic("FORMULA_CYCLE", $"Công thức {code} không được gọi chính nó.", 0, (expression ?? "").Length));
        if (decimals is { } d && (d < -12 || d > 10))
            exprErrors.Add(new FormulaDiagnostic("FORMULA_ROUND_DIGITS", "Số chữ số làm tròn kết quả phải từ -12 đến 10.", 0, 0));
        var mode = string.IsNullOrWhiteSpace(roundingMode) ? FormulaRounding.DefaultMode : roundingMode.Trim().ToUpperInvariant();
        if (!FormulaRounding.Modes.Contains(mode))
            exprErrors.Add(new FormulaDiagnostic("FORMULA_ROUNDING_MODE", "Cách làm tròn không hợp lệ.", 0, 0));

        var ok = exprErrors.Count == 0 && condErrors.Count == 0 && parsed.Ast is not null;
        return new CompileResult(ok ? new CompiledFormula(code, versionId, versionNo, expression!, parsed.Ast!, condAst is null ? null : condition, condAst,
                resultType, decimals, mode) : null,
            exprErrors, condErrors, vars, refs, exprType);
    }

    private static bool Fits(FType actual, FType declared, int? decimals) =>
        actual == declared || (declared == FType.Decimal && actual == FType.Integer) || (declared == FType.Integer && actual == FType.Decimal && decimals == 0);
}

/// <summary>
/// Walks the AST of compiled formulas – the only way a formula is executed. Decimal arithmetic throughout (no floating point); division by zero,
/// empty values, overflow, date range, call depth, cycles, the step budget and a wall-clock timeout end the run with a
/// <see cref="FormulaRuntimeException"/> carrying the position. Every variable, operation and function call is recorded in the step trace.
/// </summary>
public sealed class Interpreter
{
    private readonly FormulaLimits _limits;
    private readonly IReadOnlyDictionary<string, object?> _values;
    private readonly DateOnly _asOf;
    private readonly Func<string, CompiledFormula?> _resolve;
    private readonly Stack<CompiledFormula> _stack = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly List<FormulaTraceStep> _trace = [];

    /// <param name="values">Every variable the formulas use (nested ones included) → run-time value (null = empty).</param>
    /// <param name="resolve">Compiled formula for a FORMULA("CODE") reference (null = not configured).</param>
    public Interpreter(IReadOnlyDictionary<string, object?> values, DateOnly asOf, Func<string, CompiledFormula?> resolve, FormulaLimits? limits = null)
    {
        _values = values;
        _asOf = asOf;
        _resolve = resolve;
        _limits = limits ?? FormulaLimits.Default;
    }

    public IReadOnlyList<FormulaTraceStep> Trace => _trace;
    public bool TraceTruncated { get; private set; }
    public int Steps { get; private set; }

    /// <summary>Whether the version's application condition holds (no condition = always).</summary>
    public bool Applies(CompiledFormula f) => Guard(f, () =>
    {
        if (f.Condition is null) return true;
        _stack.Push(f);
        try
        {
            var v = Eval(f.Condition);
            if (v is not bool b) throw Null(f.Condition);
            Record(f.Condition, "CONDITION", FType.Boolean, b, f.ConditionText!);
            return b;
        }
        finally { _stack.Pop(); }
    });

    /// <summary>Evaluates the formula (not its condition) and applies the version's result rounding.</summary>
    public object? Run(CompiledFormula f) => Guard(f, () => RunInner(f));

    private T Guard<T>(CompiledFormula f, Func<T> work)
    {
        try { return work(); }
        catch (OverflowException) { throw new FormulaRuntimeException("FORMULA_OVERFLOW", "Kết quả vượt quá giới hạn số.", Current?.Code ?? f.Code); }
        catch (InvalidCastException) { throw new FormulaRuntimeException("FORMULA_TYPE_MISMATCH", "Giá trị không đúng kiểu.", Current?.Code ?? f.Code); }
    }

    private CompiledFormula? Current => _stack.Count > 0 ? _stack.Peek() : null;

    private object? RunInner(CompiledFormula f)
    {
        if (_stack.Any(x => x.Code == f.Code))
            throw new FormulaRuntimeException("FORMULA_CYCLE", $"Vòng lặp tham chiếu công thức: {string.Join(" → ", _stack.Reverse().Select(x => x.Code))} → {f.Code}.", f.Code);
        if (_stack.Count >= _limits.MaxCallDepth)
            throw new FormulaRuntimeException("FORMULA_CALL_DEPTH", $"Gọi lồng công thức quá {_limits.MaxCallDepth} cấp.", f.Code);
        _stack.Push(f);
        try
        {
            var v = Eval(f.Ast);
            if (v is decimal d)
            {
                if (f.Decimals is { } n) d = FormulaRounding.Round(d, n, f.RoundingMode);
                else if (f.ResultType == FType.Integer) d = FormulaRounding.Round(d, 0, f.RoundingMode);
                v = d;
            }
            Record(f.Ast, "RESULT", f.ResultType, v, f.Decimals is { } k ? $"{f.Code} (làm tròn {k} chữ số, {f.RoundingMode})" : f.Code);
            return v;
        }
        finally { _stack.Pop(); }
    }

    private FormulaRuntimeException Error(string code, string message, Node at) =>
        new(code, message, Current?.Code, at.Pos, at.Len);

    private FormulaRuntimeException Null(Node at) =>
        Error("FORMULA_NULL_VALUE", $"'{Text(at)}' không có giá trị (dùng COALESCE hoặc ISBLANK để xử lý giá trị trống).", at);

    private string Text(Node n)
    {
        var src = Current is { } c ? (ReferenceEquals(n, c.Condition) || IsIn(c.Condition, n) ? c.ConditionText ?? "" : c.Expression) : "";
        return n.Pos >= 0 && n.Pos + n.Len <= src.Length ? src.Substring(n.Pos, n.Len) : n.GetType().Name;
    }

    private static bool IsIn(Node? root, Node n)
    {
        if (root is null) return false;
        if (ReferenceEquals(root, n)) return true;
        return root switch
        {
            UnaryNode u => IsIn(u.Operand, n),
            PercentNode p => IsIn(p.Operand, n),
            BinaryNode b => IsIn(b.Left, n) || IsIn(b.Right, n),
            CallNode c => c.Args.Any(a => IsIn(a, n)),
            _ => false,
        };
    }

    private void Record(Node n, string kind, FType type, object? value, string? text = null)
    {
        if (_trace.Count >= _limits.MaxTraceSteps) { TraceTruncated = true; return; }
        _trace.Add(new FormulaTraceStep(Math.Max(_stack.Count - 1, 0), Current?.Code ?? "", n.Pos, n.Len, text ?? Text(n), kind, FTypes.Code(type),
            FTypes.Display(value)));
    }

    private static FType TypeOf(object? v) => v switch
    {
        decimal => FType.Decimal,
        DateOnly => FType.Date,
        bool => FType.Boolean,
        _ => FType.String,
    };

    private void Tick(Node n)
    {
        if (++Steps > _limits.MaxSteps)
            throw Error("FORMULA_STEP_BUDGET", $"Vượt giới hạn {_limits.MaxSteps} bước tính.", n);
        if ((Steps & 127) == 0 && _clock.ElapsedMilliseconds > _limits.TimeoutMs)
            throw Error("FORMULA_TIMEOUT", $"Tính quá {_limits.TimeoutMs} ms.", n);
    }

    private decimal Num(Node n)
    {
        var v = Eval(n);
        return v switch { decimal d => d, null => throw Null(n), _ => throw Error("FORMULA_TYPE_MISMATCH", "Cần số.", n) };
    }

    private DateOnly Date(Node n)
    {
        var v = Eval(n);
        return v switch { DateOnly d => d, null => throw Null(n), _ => throw Error("FORMULA_TYPE_MISMATCH", "Cần ngày.", n) };
    }

    private bool Bool(Node n)
    {
        var v = Eval(n);
        return v switch { bool b => b, null => throw Null(n), _ => throw Error("FORMULA_TYPE_MISMATCH", "Cần đúng/sai.", n) };
    }

    private int Int(Node n, int min, int max, string what)
    {
        var d = Num(n);
        if (d != decimal.Truncate(d) || d < min || d > max) throw Error("FORMULA_INVALID_ARGUMENT", $"{what} phải là số nguyên từ {min} đến {max}.", n);
        return (int)d;
    }

    private DateOnly AddDays(DateOnly d, decimal days, Node at)
    {
        if (days != decimal.Truncate(days) || Math.Abs(days) > 3_000_000) throw Error("FORMULA_DATE_OUT_OF_RANGE", "Số ngày cộng thêm không hợp lệ.", at);
        try { return d.AddDays((int)days); }
        catch (ArgumentOutOfRangeException) { throw Error("FORMULA_DATE_OUT_OF_RANGE", "Ngày nằm ngoài phạm vi.", at); }
    }

    private object? Eval(Node n)
    {
        Tick(n);
        switch (n)
        {
            case NumberNode x: return x.Value;
            case StringNode x: return x.Value;
            case DateNode x: return x.Value;
            case BoolNode x: return x.Value;
            case VarNode v:
            {
                object? val;
                if (v.Name == TypeEnvironment.AsOfDate) val = _asOf;
                else if (!_values.TryGetValue(v.Name, out val))
                    throw Error("FORMULA_INPUT_MISSING", $"Thiếu giá trị của biến {v.Name}.", v);
                Record(v, "VARIABLE", val is null ? FType.String : TypeOf(val), val);
                return val;
            }
            case PercentNode p:
            {
                var r = Num(p.Operand) / 100m;
                Record(p, "OPERATION", FType.Decimal, r);
                return r;
            }
            case UnaryNode u:
            {
                object r = u.Op == "NOT" ? !Bool(u.Operand) : -Num(u.Operand);
                Record(u, "OPERATION", TypeOf(r), r);
                return r;
            }
            case BinaryNode b:
            {
                var r = Binary(b);
                Record(b, "OPERATION", TypeOf(r), r);
                return r;
            }
            case CallNode c:
            {
                var r = Call(c);
                Record(c, "FUNCTION", TypeOf(r), r);
                return r;
            }
            case FormulaRefNode f:
            {
                var target = _resolve(f.Code) ?? throw Error("FORMULA_NOT_CONFIGURED", $"Công thức {f.Code} chưa có phiên bản đã duyệt có hiệu lực.", f);
                if (!Applies(target)) throw Error("FORMULA_NOT_APPLICABLE", $"Điều kiện áp dụng của công thức {f.Code} không thỏa.", f);
                var r = RunInner(target);
                Record(f, "FORMULA", target.ResultType, r);
                return r;
            }
            default:
                throw Error("FORMULA_SYNTAX", "Phần tử không hợp lệ.", n);
        }
    }

    private object Binary(BinaryNode b)
    {
        switch (b.Op)
        {
            case "AND": return Bool(b.Left) && Bool(b.Right);
            case "OR": return Bool(b.Left) || Bool(b.Right);
        }
        var l = Eval(b.Left);
        var r = Eval(b.Right);
        if (l is null) throw Null(b.Left);
        if (r is null) throw Null(b.Right);
        switch (b.Op)
        {
            case "+":
                if (l is DateOnly ld) return AddDays(ld, (decimal)r, b);
                return (decimal)l + (decimal)r;
            case "-":
                if (l is DateOnly ld2 && r is DateOnly rd) return (decimal)(ld2.DayNumber - rd.DayNumber);
                if (l is DateOnly ld3) return AddDays(ld3, -(decimal)r, b);
                return (decimal)l - (decimal)r;
            case "*": return (decimal)l * (decimal)r;
            case "/":
                if ((decimal)r == 0m) throw Error("FORMULA_DIVIDE_BY_ZERO", $"Chia cho 0 tại '{Text(b.Right)}'.", b.Right);
                return (decimal)l / (decimal)r;
            default:
                var cmp = Compare(l, r, b);
                return b.Op switch
                {
                    "=" => cmp == 0, "<>" => cmp != 0, "<" => cmp < 0, "<=" => cmp <= 0, ">" => cmp > 0, _ => cmp >= 0,
                };
        }
    }

    private int Compare(object l, object r, Node at) => (l, r) switch
    {
        (decimal a, decimal b) => a.CompareTo(b),
        (DateOnly a, DateOnly b) => a.CompareTo(b),
        (string a, string b) => string.CompareOrdinal(a, b),
        (bool a, bool b) => a == b ? 0 : 1,
        _ => throw Error("FORMULA_TYPE_MISMATCH", "Không so sánh được hai giá trị khác kiểu.", at),
    };

    private object? Call(CallNode c)
    {
        var a = c.Args;
        switch (c.Name)
        {
            case "IF": return Bool(a[0]) ? Eval(a[1]) : Eval(a[2]);
            case "AND":
                foreach (var x in a) if (!Bool(x)) return false;
                return true;
            case "OR":
                foreach (var x in a) if (Bool(x)) return true;
                return false;
            case "NOT": return !Bool(a[0]);
            case "IN":
            {
                var v = Eval(a[0]) ?? throw Null(a[0]);
                for (var i = 1; i < a.Count; i++)
                {
                    var o = Eval(a[i]) ?? throw Null(a[i]);
                    if (Compare(v, o, a[i]) == 0) return true;
                }
                return false;
            }
            case "MIN" or "MAX":
            {
                object? best = null;
                foreach (var x in a)
                {
                    var v = Eval(x) ?? throw Null(x);
                    if (best is null || (c.Name == "MIN" ? Compare(v, best, x) < 0 : Compare(v, best, x) > 0)) best = v;
                }
                return best;
            }
            case "ROUND" or "ROUNDDOWN" or "ROUNDUP":
            {
                var x = Num(a[0]);
                var digits = a.Count > 1 ? Int(a[1], -12, 10, "Số chữ số") : 0;
                return FormulaRounding.Round(x, digits, c.Name switch { "ROUNDDOWN" => "DOWN", "ROUNDUP" => "UP", _ => "HALF_UP" });
            }
            case "CEILING" or "FLOOR":
            {
                var x = Num(a[0]);
                var sig = a.Count > 1 ? Num(a[1]) : 1m;
                if (sig <= 0) throw Error("FORMULA_INVALID_ARGUMENT", "Bội số phải lớn hơn 0.", a.Count > 1 ? a[1] : c);
                var q = x / sig;
                return (c.Name == "CEILING" ? decimal.Ceiling(q) : decimal.Floor(q)) * sig;
            }
            case "ABS": return Math.Abs(Num(a[0]));
            case "COALESCE":
                foreach (var x in a)
                    if (Eval(x) is { } v) return v;
                return null;
            case "ISBLANK": return Eval(a[0]) is null;
            case "DATE":
            {
                var y = Int(a[0], 1900, 2200, "Năm");
                var m = Int(a[1], 1, 12, "Tháng");
                var d = Int(a[2], 1, 31, "Ngày");
                if (d > DateTime.DaysInMonth(y, m)) throw Error("FORMULA_INVALID_ARGUMENT", $"Tháng {m}/{y} không có ngày {d}.", c);
                return new DateOnly(y, m, d);
            }
            case "YEAR": return (decimal)Date(a[0]).Year;
            case "MONTH": return (decimal)Date(a[0]).Month;
            case "DAY": return (decimal)Date(a[0]).Day;
            case "DAYS": return (decimal)(Date(a[0]).DayNumber - Date(a[1]).DayNumber);
            case "EDATE":
            {
                var d = Date(a[0]);
                var m = Int(a[1], -12000, 12000, "Số tháng");
                try { return d.AddMonths(m); }
                catch (ArgumentOutOfRangeException) { throw Error("FORMULA_DATE_OUT_OF_RANGE", "Ngày nằm ngoài phạm vi.", c); }
            }
            case "ISBUSINESSHOURS":
            {
                var text = Eval(a[0]) as string ?? throw Null(a[0]);
                if (!BusinessHours.TryParseInstant(text, out var instant))
                    throw Error("FORMULA_INVALID_ARGUMENT", "Thời điểm phải theo ISO-8601, vd. 2027-01-04T09:30:00+07:00.", a[0]);
                var start = BusinessHours.DefaultStart;
                var end = BusinessHours.DefaultEnd;
                if (a.Count > 1 && !BusinessHours.TryParseTime(Eval(a[1]) as string, out start))
                    throw Error("FORMULA_INVALID_ARGUMENT", "Giờ bắt đầu phải theo dạng HH:mm.", a[1]);
                if (a.Count > 2 && !BusinessHours.TryParseTime(Eval(a[2]) as string, out end))
                    throw Error("FORMULA_INVALID_ARGUMENT", "Giờ kết thúc phải theo dạng HH:mm.", a[2]);
                if (end <= start) throw Error("FORMULA_INVALID_ARGUMENT", "Giờ kết thúc phải sau giờ bắt đầu.", c);
                return BusinessHours.IsWithin(instant, start, end);
            }
            default: throw Error("FORMULA_UNKNOWN_FUNCTION", $"Hàm '{c.Name}' không được phép.", c);
        }
    }
}
