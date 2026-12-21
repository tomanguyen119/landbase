namespace LandBase.Platform.Formulas.Engine;

/// <summary>A built-in function of the formula language (the complete list – nothing else can be called).</summary>
public sealed record FormulaFunction(string Name, int MinArgs, int MaxArgs, string Signature, string Description);

public static class FormulaFunctions
{
    public const int Variadic = 50;

    public static readonly IReadOnlyList<FormulaFunction> All =
    [
        new("IF", 3, 3, "IF(điều_kiện, giá_trị_đúng, giá_trị_sai)", "Nếu điều kiện đúng lấy giá trị thứ hai, ngược lại (ELSE) lấy giá trị thứ ba; lồng IF để có nhiều nhánh."),
        new("AND", 1, Variadic, "AND(đk1, đk2, …)", "Đúng khi mọi điều kiện đúng (cũng viết a AND b)."),
        new("OR", 1, Variadic, "OR(đk1, đk2, …)", "Đúng khi có một điều kiện đúng (cũng viết a OR b)."),
        new("NOT", 1, 1, "NOT(đk)", "Phủ định điều kiện."),
        new("IN", 2, Variadic, "IN(giá_trị, a, b, …)", "Đúng khi giá trị bằng một trong các giá trị liệt kê (vd. loại đất, địa phương)."),
        new("MIN", 1, Variadic, "MIN(a, b, …)", "Giá trị nhỏ nhất."),
        new("MAX", 1, Variadic, "MAX(a, b, …)", "Giá trị lớn nhất."),
        new("ROUND", 1, 2, "ROUND(x, n)", "Làm tròn nửa lên đến n chữ số thập phân (n âm: làm tròn đến chục, trăm, nghìn…)."),
        new("ROUNDDOWN", 1, 2, "ROUNDDOWN(x, n)", "Làm tròn về phía 0."),
        new("ROUNDUP", 1, 2, "ROUNDUP(x, n)", "Làm tròn ra xa 0."),
        new("CEILING", 1, 2, "CEILING(x, bội)", "Làm tròn lên đến bội số gần nhất (mặc định 1)."),
        new("FLOOR", 1, 2, "FLOOR(x, bội)", "Làm tròn xuống đến bội số gần nhất (mặc định 1)."),
        new("ABS", 1, 1, "ABS(x)", "Giá trị tuyệt đối."),
        new("COALESCE", 2, Variadic, "COALESCE(a, b, …)", "Giá trị đầu tiên không trống."),
        new("ISBLANK", 1, 1, "ISBLANK(x)", "Đúng khi biến không có giá trị."),
        new("DATE", 3, 3, "DATE(năm, tháng, ngày)", "Tạo ngày."),
        new("YEAR", 1, 1, "YEAR(ngày)", "Năm của ngày."),
        new("MONTH", 1, 1, "MONTH(ngày)", "Tháng của ngày."),
        new("DAY", 1, 1, "DAY(ngày)", "Ngày trong tháng."),
        new("DAYS", 2, 2, "DAYS(ngày_cuối, ngày_đầu)", "Số ngày giữa hai ngày (ngày_cuối − ngày_đầu)."),
        new("EDATE", 2, 2, "EDATE(ngày, số_tháng)", "Ngày sau (hoặc trước) một số tháng."),
        new("ISBUSINESSHOURS", 1, 3, "ISBUSINESSHOURS(thời_điểm, \"08:00\", \"17:30\")",
            "Đúng khi thời điểm (chuỗi ISO-8601, vd. biến OCCURRED_AT) rơi vào giờ hành chính Thứ Hai – Thứ Sáu theo giờ Việt Nam (Asia/Ho_Chi_Minh); " +
            "mặc định 08:00 – 17:30, có thể đổi giờ bắt đầu / kết thúc. Không tính ngày lễ."),
        new("FORMULA", 1, 1, "FORMULA(\"MÃ_CÔNG_THỨC\")", "Kết quả của công thức khác (phiên bản đã duyệt có hiệu lực cùng ngày và phạm vi)."),
    ];

    public static readonly IReadOnlyDictionary<string, FormulaFunction> ByName = All.ToDictionary(f => f.Name, StringComparer.Ordinal);
}

/// <summary>What the type checker knows: the variable dictionary and the result type of other formulas.</summary>
public sealed record TypeEnvironment(IReadOnlyDictionary<string, FType> Variables, IReadOnlyDictionary<string, FType> Formulas)
{
    /// <summary>Built-in variable: the evaluation date.</summary>
    public const string AsOfDate = "AS_OF_DATE";
}

public sealed record CheckResult(FType? Type, IReadOnlyList<FormulaDiagnostic> Errors, IReadOnlySet<string> Variables, IReadOnlySet<string> Formulas);

/// <summary>
/// Static checks before a formula can be saved or run: undeclared variables, unknown functions / formulas, argument counts and types
/// (e.g. text + number, a non-boolean IF condition). Collects every error with its position.
/// </summary>
public static class TypeChecker
{
    public static CheckResult Check(Node ast, TypeEnvironment env)
    {
        var errors = new List<FormulaDiagnostic>();
        var vars = new HashSet<string>(StringComparer.Ordinal);
        var formulas = new HashSet<string>(StringComparer.Ordinal);
        var t = Infer(ast, env, errors, vars, formulas);
        return new CheckResult(errors.Count == 0 ? t : null, errors, vars, formulas);
    }

    private static string Name(FType t) => t switch
    {
        FType.Decimal => "số thập phân", FType.Integer => "số nguyên", FType.Date => "ngày", FType.Boolean => "đúng/sai", _ => "chuỗi",
    };

    private static FType? Infer(Node n, TypeEnvironment env, List<FormulaDiagnostic> errors, HashSet<string> vars, HashSet<string> formulas)
    {
        FType? Sub(Node x) => Infer(x, env, errors, vars, formulas);
        FType? Err(string code, string msg, Node at)
        {
            errors.Add(new FormulaDiagnostic(code, msg, at.Pos, at.Len));
            return null;
        }
        bool Want(Node x, FType? actual, Func<FType, bool> ok, string expected)
        {
            if (actual is null) return false;
            if (ok(actual.Value)) return true;
            errors.Add(new FormulaDiagnostic("FORMULA_TYPE_MISMATCH", $"Cần {expected}, nhưng là {Name(actual.Value)}.", x.Pos, x.Len));
            return false;
        }

        switch (n)
        {
            case NumberNode num: return num.IsInteger ? FType.Integer : FType.Decimal;
            case StringNode: return FType.String;
            case DateNode: return FType.Date;
            case BoolNode: return FType.Boolean;
            case VarNode v:
                if (v.Name == TypeEnvironment.AsOfDate) return FType.Date;
                if (env.Variables.TryGetValue(v.Name, out var vt)) { vars.Add(v.Name); return vt; }
                return Err("FORMULA_UNDECLARED_VARIABLE", $"Biến '{v.Name}' chưa được khai báo trong từ điển biến.", v);
            case FormulaRefNode f:
                formulas.Add(f.Code);
                if (env.Formulas.TryGetValue(f.Code, out var ft)) return ft;
                return Err("FORMULA_UNKNOWN_REFERENCE", $"Không có công thức mã '{f.Code}'.", f);
            case PercentNode p:
                return Want(p.Operand, Sub(p.Operand), FTypes.IsNumeric, "số") ? FType.Decimal : null;
            case UnaryNode u:
            {
                var ot = Sub(u.Operand);
                if (u.Op == "NOT") return Want(u.Operand, ot, x => x == FType.Boolean, "đúng/sai") ? FType.Boolean : null;
                return Want(u.Operand, ot, FTypes.IsNumeric, "số") ? ot : null;
            }
            case BinaryNode b:
            {
                var l = Sub(b.Left);
                var r = Sub(b.Right);
                if (l is null || r is null) return null;
                switch (b.Op)
                {
                    case "AND" or "OR":
                        var okL = Want(b.Left, l, x => x == FType.Boolean, "đúng/sai");
                        var okR = Want(b.Right, r, x => x == FType.Boolean, "đúng/sai");
                        return okL && okR ? FType.Boolean : null;
                    case "+" or "-":
                        if (FTypes.IsNumeric(l.Value) && FTypes.IsNumeric(r.Value)) return Num(l.Value, r.Value);
                        if (l == FType.Date && r == FType.Integer) return FType.Date;
                        if (b.Op == "-" && l == FType.Date && r == FType.Date) return FType.Integer;
                        return Err("FORMULA_TYPE_MISMATCH", $"Không thể {(b.Op == "+" ? "cộng" : "trừ")} {Name(l.Value)} với {Name(r.Value)}.", b);
                    case "*":
                        if (FTypes.IsNumeric(l.Value) && FTypes.IsNumeric(r.Value)) return Num(l.Value, r.Value);
                        return Err("FORMULA_TYPE_MISMATCH", $"Không thể nhân {Name(l.Value)} với {Name(r.Value)}.", b);
                    case "/":
                        if (FTypes.IsNumeric(l.Value) && FTypes.IsNumeric(r.Value)) return FType.Decimal;
                        return Err("FORMULA_TYPE_MISMATCH", $"Không thể chia {Name(l.Value)} cho {Name(r.Value)}.", b);
                    default: // comparisons
                        var comparable = (FTypes.IsNumeric(l.Value) && FTypes.IsNumeric(r.Value)) || l == r;
                        if (!comparable) return Err("FORMULA_TYPE_MISMATCH", $"Không so sánh được {Name(l.Value)} với {Name(r.Value)}.", b);
                        if (b.Op is not ("=" or "<>") && l == FType.Boolean)
                            return Err("FORMULA_TYPE_MISMATCH", "Giá trị đúng/sai chỉ so sánh bằng (=) hoặc khác (<>).", b);
                        return FType.Boolean;
                }
            }
            case CallNode c:
                return Call(c, Sub, Err, Want);
            default:
                return Err("FORMULA_SYNTAX", "Phần tử không hợp lệ.", n);
        }
    }

    private static FType Num(FType a, FType b) => a == FType.Integer && b == FType.Integer ? FType.Integer : FType.Decimal;

    /// <summary>Common type of IF branches / COALESCE / MIN / IN: equal, or both numeric (DECIMAL unless both INTEGER).</summary>
    internal static FType? Unify(FType a, FType b) => a == b ? a : FTypes.IsNumeric(a) && FTypes.IsNumeric(b) ? FType.Decimal : null;

    private static FType? Call(CallNode c, Func<Node, FType?> sub, Func<string, string, Node, FType?> err,
        Func<Node, FType?, Func<FType, bool>, string, bool> want)
    {
        if (!FormulaFunctions.ByName.TryGetValue(c.Name, out var fn))
            return err("FORMULA_UNKNOWN_FUNCTION", $"Hàm '{c.Name}' không có trong danh sách hàm được phép.", c);
        if (c.Args.Count < fn.MinArgs || c.Args.Count > fn.MaxArgs)
            return err("FORMULA_ARGUMENT_COUNT", fn.MinArgs == fn.MaxArgs
                ? $"{c.Name} cần đúng {fn.MinArgs} tham số: {fn.Signature}."
                : $"{c.Name} cần {fn.MinArgs}{(fn.MaxArgs == FormulaFunctions.Variadic ? " tham số trở lên" : $"–{fn.MaxArgs} tham số")}: {fn.Signature}.", c);
        var types = c.Args.Select(sub).ToList();
        if (types.Any(t => t is null)) return null;
        var ts = types.Select(t => t!.Value).ToList();
        bool AllOk(int from, Func<FType, bool> ok, string expected)
        {
            var good = true;
            for (var i = from; i < ts.Count; i++) good &= want(c.Args[i], ts[i], ok, expected);
            return good;
        }
        FType? UnifyAll(int from)
        {
            FType acc = ts[from];
            for (var i = from + 1; i < ts.Count; i++)
            {
                var u = Unify(acc, ts[i]);
                if (u is null) return err("FORMULA_TYPE_MISMATCH", $"Các giá trị của {c.Name} phải cùng kiểu.", c.Args[i]);
                acc = u.Value;
            }
            return acc;
        }
        static bool IsInt(FType t) => t == FType.Integer;
        switch (c.Name)
        {
            case "IF":
                if (!want(c.Args[0], ts[0], x => x == FType.Boolean, "điều kiện đúng/sai")) return null;
                var u = Unify(ts[1], ts[2]);
                return u ?? err("FORMULA_TYPE_MISMATCH", "Hai nhánh của IF phải cùng kiểu.", c);
            case "AND" or "OR" or "NOT":
                return AllOk(0, x => x == FType.Boolean, "đúng/sai") ? FType.Boolean : null;
            case "IN":
                return UnifyAll(0) is null ? null : FType.Boolean;
            case "MIN" or "MAX":
                if (ts.All(x => x == FType.Date)) return FType.Date;
                return AllOk(0, FTypes.IsNumeric, "số") ? (ts.All(IsInt) ? FType.Integer : FType.Decimal) : null;
            case "ROUND" or "ROUNDDOWN" or "ROUNDUP" or "CEILING" or "FLOOR":
            {
                var ok = want(c.Args[0], ts[0], FTypes.IsNumeric, "số");
                if (ts.Count == 2) ok &= c.Name.StartsWith("ROUND", StringComparison.Ordinal)
                    ? want(c.Args[1], ts[1], IsInt, "số nguyên (số chữ số)")
                    : want(c.Args[1], ts[1], FTypes.IsNumeric, "số (bội số)");
                return ok ? ts[0] : null;
            }
            case "ABS":
                return want(c.Args[0], ts[0], FTypes.IsNumeric, "số") ? ts[0] : null;
            case "COALESCE":
                return UnifyAll(0);
            case "ISBLANK":
                return FType.Boolean;
            case "DATE":
                return AllOk(0, IsInt, "số nguyên") ? FType.Date : null;
            case "YEAR" or "MONTH" or "DAY":
                return want(c.Args[0], ts[0], x => x == FType.Date, "ngày") ? FType.Integer : null;
            case "DAYS":
                return AllOk(0, x => x == FType.Date, "ngày") ? FType.Integer : null;
            case "EDATE":
                return want(c.Args[0], ts[0], x => x == FType.Date, "ngày") & want(c.Args[1], ts[1], IsInt, "số nguyên (số tháng)") ? FType.Date : null;
            case "ISBUSINESSHOURS":
                return AllOk(0, x => x == FType.String, "chuỗi (thời điểm ISO-8601 / giờ HH:mm)") ? FType.Boolean : null;
            default:
                return err("FORMULA_UNKNOWN_FUNCTION", $"Hàm '{c.Name}' không được phép.", c);
        }
    }
}
