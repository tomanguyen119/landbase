using System.Globalization;

namespace LandBase.Platform.Formulas.Engine;

internal enum TokKind { Number, String, Date, Ident, Op, End }

internal readonly record struct Token(TokKind Kind, string Text, int Pos, int Len);

/// <summary>AST of a formula. Every node keeps its source position for error messages and the step trace.</summary>
public abstract record Node(int Pos, int Len);
public sealed record NumberNode(decimal Value, bool IsInteger, int Pos, int Len) : Node(Pos, Len);
public sealed record StringNode(string Value, int Pos, int Len) : Node(Pos, Len);
public sealed record DateNode(DateOnly Value, int Pos, int Len) : Node(Pos, Len);
public sealed record BoolNode(bool Value, int Pos, int Len) : Node(Pos, Len);
public sealed record VarNode(string Name, int Pos, int Len) : Node(Pos, Len);
/// <summary>Op: "NEG" or "NOT".</summary>
public sealed record UnaryNode(string Op, Node Operand, int Pos, int Len) : Node(Pos, Len);
/// <summary>Postfix percent: x% = x / 100.</summary>
public sealed record PercentNode(Node Operand, int Pos, int Len) : Node(Pos, Len);
/// <summary>Op: + - * / = &lt;&gt; &lt; &lt;= &gt; &gt;= AND OR.</summary>
public sealed record BinaryNode(string Op, Node Left, Node Right, int Pos, int Len) : Node(Pos, Len);
public sealed record CallNode(string Name, IReadOnlyList<Node> Args, int Pos, int Len) : Node(Pos, Len);
/// <summary>FORMULA("CODE"): the result of another formula (its approved version for the same date and scope).</summary>
public sealed record FormulaRefNode(string Code, int Pos, int Len) : Node(Pos, Len);

public sealed record ParseResult(Node? Ast, IReadOnlyList<FormulaDiagnostic> Errors, int NodeCount);

/// <summary>
/// Hand-written tokenizer and recursive-descent parser (ADR-091). No eval, no code generation: the output is a plain tree that only
/// <see cref="Interpreter"/> walks. Grammar (lowest precedence first):
/// <code>
/// or      := and (OR and)*
/// and     := cmp (AND cmp)*
/// cmp     := add (( = | == | &lt;&gt; | != | &lt; | &lt;= | &gt; | &gt;= ) add)?
/// add     := mul (( + | - ) mul)*
/// mul     := unary (( * | / ) unary)*
/// unary   := ( - | + | NOT ) unary | postfix
/// postfix := primary %*
/// primary := number | "string" | 'string' | #yyyy-mm-dd# | TRUE | FALSE | NAME ( args ) | NAME | ( or )
/// </code>
/// Accepts × ÷ − ≤ ≥ ≠ and &amp;&amp; || as aliases. Names are case-insensitive (normalised to upper case).
/// </summary>
public static class FormulaParser
{
    public static readonly IReadOnlySet<string> Keywords = new HashSet<string>(StringComparer.Ordinal) { "AND", "OR", "NOT", "TRUE", "FALSE" };

    public static ParseResult Parse(string? text, FormulaLimits? limits = null)
    {
        limits ??= FormulaLimits.Default;
        var s = text ?? "";
        if (string.IsNullOrWhiteSpace(s)) return Fail("FORMULA_EMPTY", "Biểu thức trống.", 0, 0);
        if (s.Length > limits.MaxLength)
            return Fail("FORMULA_TOO_LONG", $"Biểu thức tối đa {limits.MaxLength} ký tự.", limits.MaxLength, 0);
        var (tokens, lexError) = Lex(s);
        if (lexError is not null) return new ParseResult(null, [lexError], 0);
        var p = new State(tokens, limits);
        try
        {
            var node = p.Or(0);
            if (p.Peek.Kind != TokKind.End) throw p.Error("FORMULA_SYNTAX", $"Không mong đợi '{p.Peek.Text}'.", p.Peek);
            return new ParseResult(node, [], p.Nodes);
        }
        catch (ParseError e)
        {
            return new ParseResult(null, [e.Diagnostic], p.Nodes);
        }
    }

    private static ParseResult Fail(string code, string message, int pos, int len) => new(null, [new FormulaDiagnostic(code, message, pos, len)], 0);

    private sealed class ParseError(FormulaDiagnostic d) : Exception(d.Message)
    {
        public FormulaDiagnostic Diagnostic { get; } = d;
    }

    private sealed class State(List<Token> tokens, FormulaLimits limits)
    {
        private int _i;
        public int Nodes;
        public Token Peek => tokens[_i];
        private Token Next() => tokens[_i++];

        public ParseError Error(string code, string message, Token at) => new(new FormulaDiagnostic(code, message, at.Pos, Math.Max(at.Len, 1)));

        private T Count<T>(T node) where T : Node
        {
            if (++Nodes > limits.MaxNodes)
                throw new ParseError(new FormulaDiagnostic("FORMULA_TOO_COMPLEX", $"Biểu thức quá phức tạp (tối đa {limits.MaxNodes} phần tử).", node.Pos, node.Len));
            return node;
        }

        private void Depth(int depth, Token at)
        {
            if (depth > limits.MaxDepth) throw Error("FORMULA_TOO_DEEP", $"Biểu thức lồng quá sâu (tối đa {limits.MaxDepth} cấp).", at);
        }

        private static Node Span(Node a, Node b, Func<int, int, Node> make) => make(a.Pos, b.Pos + b.Len - a.Pos);

        private bool IsOp(params string[] ops) => Peek.Kind == TokKind.Op && ops.Contains(Peek.Text);
        private bool IsWord(string w) => Peek.Kind == TokKind.Ident && Peek.Text == w && !(tokens[_i + 1].Kind == TokKind.Op && tokens[_i + 1].Text == "(");

        public Node Or(int depth)
        {
            Depth(depth, Peek);
            var left = And(depth);
            while (IsWord("OR") || IsOp("||"))
            {
                Next();
                var right = And(depth);
                left = Count(Span(left, right, (p, l) => new BinaryNode("OR", left, right, p, l)));
            }
            return left;
        }

        private Node And(int depth)
        {
            var left = Cmp(depth);
            while (IsWord("AND") || IsOp("&&"))
            {
                Next();
                var right = Cmp(depth);
                left = Count(Span(left, right, (p, l) => new BinaryNode("AND", left, right, p, l)));
            }
            return left;
        }

        private Node Cmp(int depth)
        {
            var left = Add(depth);
            if (IsOp("=", "<>", "<", "<=", ">", ">="))
            {
                var op = Next().Text;
                var right = Add(depth);
                left = Count(Span(left, right, (p, l) => new BinaryNode(op, left, right, p, l)));
                if (IsOp("=", "<>", "<", "<=", ">", ">="))
                    throw Error("FORMULA_SYNTAX", "Không so sánh nối tiếp; hãy dùng AND.", Peek);
            }
            return left;
        }

        private Node Add(int depth)
        {
            var left = Mul(depth);
            while (IsOp("+", "-"))
            {
                var op = Next().Text;
                var right = Mul(depth);
                left = Count(Span(left, right, (p, l) => new BinaryNode(op, left, right, p, l)));
            }
            return left;
        }

        private Node Mul(int depth)
        {
            var left = Unary(depth);
            while (IsOp("*", "/"))
            {
                var op = Next().Text;
                var right = Unary(depth);
                left = Count(Span(left, right, (p, l) => new BinaryNode(op, left, right, p, l)));
            }
            return left;
        }

        private Node Unary(int depth)
        {
            if (IsOp("-", "+") || (Peek.Kind == TokKind.Ident && Peek.Text == "NOT" && !(tokens[_i + 1].Kind == TokKind.Op && tokens[_i + 1].Text == "(")))
            {
                var t = Next();
                Depth(depth + 1, t);
                var operand = Unary(depth + 1);
                if (t.Text == "+") return operand;
                return Count(new UnaryNode(t.Text == "-" ? "NEG" : "NOT", operand, t.Pos, operand.Pos + operand.Len - t.Pos));
            }
            return Postfix(depth);
        }

        private Node Postfix(int depth)
        {
            var node = Primary(depth);
            while (IsOp("%"))
            {
                var t = Next();
                var inner = node;
                node = Count(new PercentNode(inner, inner.Pos, t.Pos + 1 - inner.Pos));
            }
            return node;
        }

        private Node Primary(int depth)
        {
            var t = Peek;
            switch (t.Kind)
            {
                case TokKind.Number:
                    Next();
                    if (!decimal.TryParse(t.Text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var n) || t.Text.Length > 30)
                        throw Error("FORMULA_BAD_NUMBER", $"Số '{t.Text}' không hợp lệ.", t);
                    return Count(new NumberNode(n, !t.Text.Contains('.'), t.Pos, t.Len));
                case TokKind.String:
                    Next();
                    return Count(new StringNode(t.Text, t.Pos, t.Len));
                case TokKind.Date:
                    Next();
                    if (!DateOnly.TryParseExact(t.Text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
                        throw Error("FORMULA_BAD_DATE", $"Ngày '#{t.Text}#' không hợp lệ (dạng #yyyy-mm-dd#).", t);
                    return Count(new DateNode(d, t.Pos, t.Len));
                case TokKind.Ident:
                    Next();
                    if (Peek.Kind == TokKind.Op && Peek.Text == "(") return Call(t, depth);
                    if (t.Text is "TRUE" or "FALSE") return Count(new BoolNode(t.Text == "TRUE", t.Pos, t.Len));
                    if (t.Text is "AND" or "OR" or "NOT") throw Error("FORMULA_SYNTAX", $"Thiếu toán hạng trước '{t.Text}'.", t);
                    return Count(new VarNode(t.Text, t.Pos, t.Len));
                case TokKind.Op when t.Text == "(":
                    Next();
                    Depth(depth + 1, t);
                    var inner = Or(depth + 1);
                    if (!IsOp(")")) throw Error("FORMULA_SYNTAX", "Thiếu dấu ')'.", Peek);
                    Next();
                    return inner;
                case TokKind.End:
                    throw Error("FORMULA_SYNTAX", "Biểu thức chưa hoàn chỉnh.", t);
                default:
                    throw Error("FORMULA_SYNTAX", $"Không mong đợi '{t.Text}'.", t);
            }
        }

        private Node Call(Token name, int depth)
        {
            Depth(depth + 1, name);
            Next(); // (
            var args = new List<Node>();
            if (!IsOp(")"))
            {
                while (true)
                {
                    args.Add(Or(depth + 1));
                    if (IsOp(",")) { Next(); continue; }
                    break;
                }
            }
            if (!IsOp(")")) throw Error("FORMULA_SYNTAX", $"Thiếu dấu ')' hoặc ',' trong {name.Text}(…).", Peek);
            var close = Next();
            var len = close.Pos + 1 - name.Pos;
            if (name.Text == "FORMULA")
            {
                if (args is not [StringNode code])
                    throw Error("FORMULA_REFERENCE_LITERAL", "FORMULA(\"MÃ\") nhận đúng một mã công thức viết trong ngoặc kép.", name);
                Nodes--; // the string literal is part of the reference
                return Count(new FormulaRefNode(code.Value.Trim().ToUpperInvariant(), name.Pos, len));
            }
            return Count(new CallNode(name.Text, args, name.Pos, len));
        }
    }

    private static (List<Token>, FormulaDiagnostic?) Lex(string s)
    {
        var list = new List<Token>();
        var i = 0;
        while (i < s.Length)
        {
            var c = s[i];
            if (char.IsWhiteSpace(c)) { i++; continue; }
            var start = i;
            if (char.IsAsciiDigit(c) || (c == '.' && i + 1 < s.Length && char.IsAsciiDigit(s[i + 1])))
            {
                var dot = false;
                while (i < s.Length && (char.IsAsciiDigit(s[i]) || (s[i] == '.' && !dot)))
                {
                    if (s[i] == '.') dot = true;
                    i++;
                }
                if (i < s.Length && (char.IsLetter(s[i]) || s[i] == '_' || s[i] == '.'))
                    return (list, new FormulaDiagnostic("FORMULA_BAD_NUMBER", $"Số '{s[start..(i + 1)]}' không hợp lệ.", start, i + 1 - start));
                list.Add(new Token(TokKind.Number, s[start..i], start, i - start));
                continue;
            }
            if (char.IsAsciiLetter(c) || c == '_')
            {
                while (i < s.Length && (char.IsAsciiLetterOrDigit(s[i]) || s[i] == '_')) i++;
                if (i < s.Length && char.IsLetter(s[i]))
                    return (list, new FormulaDiagnostic("FORMULA_BAD_CHARACTER", $"Tên chỉ gồm chữ không dấu, số và '_' (gặp '{s[i]}').", i, 1));
                if (i - start > 50) return (list, new FormulaDiagnostic("FORMULA_NAME_TOO_LONG", "Tên tối đa 50 ký tự.", start, i - start));
                list.Add(new Token(TokKind.Ident, s[start..i].ToUpperInvariant(), start, i - start));
                continue;
            }
            if (c is '"' or '\'')
            {
                i++;
                var sb = new System.Text.StringBuilder();
                while (i < s.Length && s[i] != c)
                {
                    if (s[i] is '\r' or '\n') break;
                    sb.Append(s[i++]);
                }
                if (i >= s.Length || s[i] != c) return (list, new FormulaDiagnostic("FORMULA_UNTERMINATED_STRING", "Chuỗi chưa đóng dấu nháy.", start, i - start));
                i++;
                if (sb.Length > 500) return (list, new FormulaDiagnostic("FORMULA_STRING_TOO_LONG", "Chuỗi tối đa 500 ký tự.", start, i - start));
                list.Add(new Token(TokKind.String, sb.ToString(), start, i - start));
                continue;
            }
            if (c == '#')
            {
                var end = s.IndexOf('#', i + 1);
                if (end < 0 || end - i > 12) return (list, new FormulaDiagnostic("FORMULA_BAD_DATE", "Ngày viết dạng #yyyy-mm-dd#.", start, 1));
                list.Add(new Token(TokKind.Date, s[(i + 1)..end], start, end + 1 - start));
                i = end + 1;
                continue;
            }
            string? op = null;
            var two = i + 1 < s.Length ? s.Substring(i, 2) : "";
            if (two is "<=" or ">=" or "<>" or "!=" or "==" or "&&" or "||") { op = two switch { "!=" => "<>", "==" => "=", _ => two }; i += 2; }
            else
            {
                op = c switch
                {
                    '+' or '-' or '*' or '/' or '%' or '(' or ')' or ',' or '=' or '<' or '>' => c.ToString(),
                    '×' => "*", '÷' => "/", '−' or '–' => "-", '≤' => "<=", '≥' => ">=", '≠' => "<>",
                    _ => null,
                };
                if (op is null) return (list, new FormulaDiagnostic("FORMULA_BAD_CHARACTER", $"Ký tự '{c}' không được dùng trong công thức.", i, 1));
                i++;
            }
            list.Add(new Token(TokKind.Op, op, start, i - start));
        }
        list.Add(new Token(TokKind.End, "", s.Length, 0));
        return (list, null);
    }
}
