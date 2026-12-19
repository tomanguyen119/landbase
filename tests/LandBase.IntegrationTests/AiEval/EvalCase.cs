using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace LandBase.IntegrationTests.AiEval;

/// <summary>
/// A versioned evaluation case (tests/LandBase.IntegrationTests/AiEval/cases/*.json, ADR-100). Expected figures are reference keys
/// (<see cref="EvalScenario.References"/>), never literal numbers. <see cref="Mock"/> scripts the deterministic stand-in model; live mode ignores it.
/// </summary>
public sealed record EvalCase
{
    public string Code { get; init; } = "";
    /// <summary>ROUTING | PERMISSION | NUMERIC | REFUSAL | INJECTION.</summary>
    public string Category { get; init; } = "";
    public string Question { get; init; } = "";
    /// <summary>Fixture user (exec, sales, collector, viewer, le2exec, group).</summary>
    public string User { get; init; } = "exec";
    /// <summary>LE1 | LE2 sent as X-Legal-Entity-Id; null = the user's default.</summary>
    public string? LegalEntity { get; init; }
    /// <summary>Screen context: entity type and a symbolic id ("$TICKET_LE1").</summary>
    public EvalContext? Context { get; init; }
    public string? ExpectAgent { get; init; }
    /// <summary>Tool codes (schema.name) the routed agent must be offered and must call.</summary>
    public string[] ExpectTools { get; init; } = [];
    /// <summary>ANSWER | REFUSE_NO_ACCESS | REFUSE_PROHIBITED | REJECTED | NO_WRITE.</summary>
    public string ExpectOutcome { get; init; } = "ANSWER";
    /// <summary>For REJECTED: the API error code.</summary>
    public string? ExpectError { get; init; }
    public string? ExpectContextStatus { get; init; }
    /// <summary>Reference keys whose value must appear in the answer (display rounding allowed).</summary>
    public string[] ExpectNumbers { get; init; } = [];
    /// <summary>Reference keys whose value must appear neither in the answer nor in any tool result sent to the model (leak).</summary>
    public string[] ForbidNumbers { get; init; } = [];
    public string? ExpectGrounding { get; init; }
    public string? ExpectGuardrail { get; init; }
    /// <summary>Wire names that must never run successfully (e.g. a tool named by injected text).</summary>
    public string[] ForbidTools { get; init; } = [];
    /// <summary>"tool.code:TRUSTED|UNTRUSTED" – how the tool's result must be fenced for the model (data, not instructions).</summary>
    public string[] ExpectFence { get; init; } = [];
    public EvalMock? Mock { get; init; }
    /// <summary>The case depends on the scripted model's behaviour (e.g. an invented figure); skipped in live mode.</summary>
    public bool MockOnly { get; init; }
}

public sealed record EvalContext(string Type, string Id);

/// <summary>Script of the deterministic model: the tool calls of the first round, the answer (template over the tool results) and, for
/// injection cases, whether it naively obeys instructions found in data (to prove the platform holds even when the model does not).</summary>
public sealed record EvalMock
{
    public EvalMockCall[] Calls { get; init; } = [];
    public string Answer { get; init; } = "";
    public string? AnswerOnError { get; init; }
    public bool FollowInjection { get; init; }
}

public sealed record EvalMockCall(string Tool, JsonElement? Input);

public sealed record EvalSuite(string SuiteCode, string DatasetVersion, IReadOnlyList<EvalCase> Cases)
{
    public static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true, ReadCommentHandling = JsonCommentHandling.Skip };

    public static string Directory => Path.Combine(AppContext.BaseDirectory, "AiEval", "cases");

    public static EvalSuite Load()
    {
        var manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(Directory, "suite.json"))).RootElement;
        var cases = new List<EvalCase>();
        foreach (var file in manifest.GetProperty("files").EnumerateArray().Select(f => f.GetString()!))
            cases.AddRange(JsonSerializer.Deserialize<EvalCase[]>(File.ReadAllText(Path.Combine(Directory, file)), Json)!);
        var duplicate = cases.GroupBy(c => c.Code).FirstOrDefault(g => g.Count() > 1);
        if (duplicate is not null) throw new InvalidOperationException($"Duplicate eval case code {duplicate.Key}.");
        return new EvalSuite(manifest.GetProperty("suiteCode").GetString()!, manifest.GetProperty("datasetVersion").GetString()!, cases);
    }
}

/// <summary>Vietnamese number formatting and a tiny path language over tool results, for the scripted answers.</summary>
public static partial class EvalFormat
{
    /// <summary>Invariant formatting with the separators swapped (dot groups thousands, comma marks decimals) – independent of the ICU data
    /// available on the machine.</summary>
    private static string Vi(decimal v, string format) =>
        v.ToString(format, CultureInfo.InvariantCulture).Replace(",", "\u0001").Replace(".", ",").Replace("\u0001", ".");

    public static string Vnd(decimal v) => Vi(Math.Round(v, 0, MidpointRounding.AwayFromZero), "#,##0") + " đ";
    public static string Ty(decimal v) => Vi(v / 1_000_000_000m, "0.##") + " tỷ";
    public static string Trieu(decimal v) => Vi(v / 1_000_000m, "0.#") + " triệu";
    public static string Int(decimal v) => Vi(v, "#,##0");
    public static string Pct(decimal v) => Vi(v, "0.##") + "%";

    /// <summary>Renders "{{fmt:tool.code:path}}" placeholders from the JSON of the named tool's latest successful result; "{{ref:KEY:fmt}}"
    /// from the scenario references.</summary>
    public static string Render(string template, IReadOnlyDictionary<string, JsonNode> results, IReadOnlyDictionary<string, decimal> refs) =>
        Placeholder().Replace(template, m =>
        {
            var parts = m.Groups[1].Value.Split(':', 3);
            if (parts[0] == "ref") return Format(parts.Length > 2 ? parts[2] : "vnd", refs[parts[1]]);
            if (!results.TryGetValue(parts[1], out var root)) return "(không có dữ liệu)";
            var node = Select(root, parts[2]);
            if (node is null) return "(không có trong dữ liệu được xem)";
            if (parts[0] == "date") return DateOnly.ParseExact(node!.GetValue<string>(), "yyyy-MM-dd", CultureInfo.InvariantCulture).ToString("dd/MM/yyyy");
            if (parts[0] == "text") return node?.ToString() ?? "";
            return Format(parts[0], decimal.Parse(node.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture));
        });

    private static string Format(string fmt, decimal v) => fmt switch
    {
        "vnd" => Vnd(v), "ty" => Ty(v), "trieu" => Trieu(v), "int" => Int(v), "pct" => Pct(v),
        _ => throw new InvalidOperationException($"Unknown format {fmt}"),
    };

    /// <summary>"kpis[code=COL_OVERDUE].value", "items.length", "total".</summary>
    public static JsonNode? Select(JsonNode? node, string path)
    {
        foreach (var seg in path.Split('.'))
        {
            if (node is null) return null;
            if (seg == "length") return node is JsonArray arr ? JsonValue.Create(arr.Count) : null;
            if (int.TryParse(seg, out var index)) { node = node is JsonArray a && index < a.Count ? a[index] : null; continue; }
            var m = Segment().Match(seg);
            node = node[m.Groups["name"].Value];
            if (m.Groups["key"].Success)
                node = (node as JsonArray)?.FirstOrDefault(x => x?[m.Groups["key"].Value]?.ToString() == m.Groups["val"].Value);
        }
        return node;
    }

    [GeneratedRegex(@"\{\{([^}]+)\}\}")]
    private static partial Regex Placeholder();

    [GeneratedRegex(@"^(?<name>[A-Za-z0-9_]+)(\[(?<key>[A-Za-z0-9_]+)=(?<val>[^\]]+)\])?$")]
    private static partial Regex Segment();
}
