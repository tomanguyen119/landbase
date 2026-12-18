using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using LandBase.Platform.Abstractions;
using LandBase.SharedKernel;

namespace LandBase.Platform.Notifications;

/// <summary>A condition tree (ADR-081): an AND / OR group of leaves and at most one more level of groups. No expression, no code.</summary>
public abstract record AutomationCondition;
public sealed record ConditionGroup(string Op, IReadOnlyList<AutomationCondition> Items) : AutomationCondition;
public sealed record ConditionLeaf(string Field, string Operator, JsonNode? Value) : AutomationCondition;

/// <summary>Parsing (server-side validation against the trigger's typed fields) and evaluation of conditions.</summary>
public static class AutomationConditions
{
    public const int MaxDepth = 2;
    public const int MaxItems = 20;

    /// <summary>Operators allowed per field type (anything else is refused).</summary>
    public static readonly IReadOnlyDictionary<string, string[]> Operators = new Dictionary<string, string[]>
    {
        [AutomationFieldTypes.String] = ["EQ", "NEQ", "CONTAINS", "IN", "NOT_IN", "IS_EMPTY", "IS_NOT_EMPTY"],
        [AutomationFieldTypes.Enum] = ["EQ", "NEQ", "IN", "NOT_IN", "IS_EMPTY", "IS_NOT_EMPTY"],
        [AutomationFieldTypes.Number] = ["EQ", "NEQ", "GT", "GTE", "LT", "LTE", "IS_EMPTY", "IS_NOT_EMPTY"],
        [AutomationFieldTypes.Date] = ["EQ", "GT", "GTE", "LT", "LTE", "IS_EMPTY", "IS_NOT_EMPTY"],
        [AutomationFieldTypes.Bool] = ["EQ"],
        [AutomationFieldTypes.Id] = ["EQ", "NEQ", "IN", "NOT_IN", "IS_EMPTY", "IS_NOT_EMPTY"],
    };

    private static readonly string[] NoValue = ["IS_EMPTY", "IS_NOT_EMPTY"];
    private static readonly string[] ListValue = ["IN", "NOT_IN"];

    public static ConditionGroup Empty { get; } = new("AND", []);

    /// <summary>Validates a condition document; null / empty object = no condition (always true).</summary>
    public static ConditionGroup Parse(JsonElement? json, AutomationTrigger trigger)
    {
        if (json is not { } e || e.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) return Empty;
        if (e.ValueKind != JsonValueKind.Object) throw Invalid("Điều kiện phải là một nhóm AND / OR.");
        if (!e.TryGetProperty("op", out _) && !e.TryGetProperty("items", out _) && !e.EnumerateObject().Any()) return Empty;
        return ParseGroup(e, trigger, 1);
    }

    private static ValidationException Invalid(string message) => ValidationException.For("condition", message);

    private static ConditionGroup ParseGroup(JsonElement e, AutomationTrigger trigger, int depth)
    {
        if (depth > MaxDepth) throw Invalid($"Điều kiện lồng tối đa {MaxDepth} cấp.");
        var op = e.TryGetProperty("op", out var o) && o.ValueKind == JsonValueKind.String ? o.GetString()!.ToUpperInvariant() : "";
        if (op is not ("AND" or "OR")) throw Invalid("Nhóm điều kiện dùng AND hoặc OR.");
        if (!e.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array) throw Invalid("Nhóm điều kiện cần danh sách items.");
        if (items.GetArrayLength() > MaxItems) throw Invalid($"Tối đa {MaxItems} điều kiện mỗi nhóm.");
        var list = new List<AutomationCondition>();
        foreach (var item in items.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) throw Invalid("Mỗi điều kiện là một đối tượng.");
            list.Add(item.TryGetProperty("items", out _) ? ParseGroup(item, trigger, depth + 1) : ParseLeaf(item, trigger));
        }
        return new ConditionGroup(op, list);
    }

    private static ConditionLeaf ParseLeaf(JsonElement e, AutomationTrigger trigger)
    {
        var key = e.TryGetProperty("field", out var f) && f.ValueKind == JsonValueKind.String ? f.GetString()! : "";
        var field = trigger.Fields.FirstOrDefault(x => x.Key == key) ?? throw Invalid($"Trường '{key}' không có trong sự kiện {trigger.Code}.");
        var op = e.TryGetProperty("operator", out var o) && o.ValueKind == JsonValueKind.String ? o.GetString()!.ToUpperInvariant() : "";
        if (!Operators[field.Type].Contains(op)) throw Invalid($"Phép so sánh '{op}' không dùng được cho trường {key} ({field.Type}).");
        if (NoValue.Contains(op)) return new ConditionLeaf(key, op, null);
        if (!e.TryGetProperty("value", out var v) || v.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            throw Invalid($"Nhập giá trị so sánh cho trường {key}.");
        if (ListValue.Contains(op))
        {
            if (v.ValueKind != JsonValueKind.Array || v.GetArrayLength() is 0 or > 50) throw Invalid($"Trường {key}: danh sách 1–50 giá trị.");
            var arr = new JsonArray();
            foreach (var x in v.EnumerateArray()) arr.Add(Scalar(x, field));
            return new ConditionLeaf(key, op, arr);
        }
        return new ConditionLeaf(key, op, Scalar(v, field));
    }

    /// <summary>A comparison value checked against the field type (enum values from the trigger's list).</summary>
    private static JsonNode Scalar(JsonElement v, AutomationField field)
    {
        var text = v.ValueKind == JsonValueKind.String ? v.GetString()! : v.GetRawText();
        switch (field.Type)
        {
            case AutomationFieldTypes.Enum:
                var code = text.Trim().ToUpperInvariant();
                if (field.Values is { } values && !values.Contains(code)) throw Invalid($"Trường {field.Key}: giá trị '{text}' không hợp lệ.");
                return JsonValue.Create(code)!;
            case AutomationFieldTypes.String:
                if (text.Length > 200) throw Invalid($"Trường {field.Key}: tối đa 200 ký tự.");
                return JsonValue.Create(text)!;
            case AutomationFieldTypes.Number:
                return decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out var d) ? JsonValue.Create(d)!
                    : throw Invalid($"Trường {field.Key}: cần một số.");
            case AutomationFieldTypes.Id:
                return long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) && id > 0 ? JsonValue.Create(id)!
                    : throw Invalid($"Trường {field.Key}: cần một mã số.");
            case AutomationFieldTypes.Date:
                return DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                    ? JsonValue.Create(date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))!
                    : throw Invalid($"Trường {field.Key}: ngày dạng yyyy-MM-dd.");
            case AutomationFieldTypes.Bool:
                return v.ValueKind is JsonValueKind.True or JsonValueKind.False ? JsonValue.Create(v.GetBoolean())!
                    : bool.TryParse(text, out var b) ? JsonValue.Create(b)! : throw Invalid($"Trường {field.Key}: đúng / sai.");
            default:
                throw Invalid($"Kiểu trường {field.Type} không được hỗ trợ.");
        }
    }

    /// <summary>Canonical JSON of a parsed condition (what is stored).</summary>
    public static string ToJson(ConditionGroup group) => ToNode(group).ToJsonString();

    private static JsonNode ToNode(AutomationCondition c) => c switch
    {
        ConditionGroup g => new JsonObject { ["op"] = g.Op, ["items"] = new JsonArray(g.Items.Select(ToNode).ToArray()) },
        ConditionLeaf l => new JsonObject { ["field"] = l.Field, ["operator"] = l.Operator, ["value"] = l.Value?.DeepClone() },
        _ => throw new InvalidOperationException(),
    };

    public static bool Evaluate(ConditionGroup group, IReadOnlyDictionary<string, object?> fields, AutomationTrigger trigger)
    {
        if (group.Items.Count == 0) return true;
        var results = group.Items.Select(i => i switch
        {
            ConditionGroup g => Evaluate(g, fields, trigger),
            ConditionLeaf l => EvaluateLeaf(l, fields, trigger),
            _ => false,
        });
        return group.Op == "OR" ? results.Any(r => r) : results.All(r => r);
    }

    private static bool EvaluateLeaf(ConditionLeaf l, IReadOnlyDictionary<string, object?> fields, AutomationTrigger trigger)
    {
        var field = trigger.Fields.FirstOrDefault(f => f.Key == l.Field);
        if (field is null) return false;
        var actual = AutomationValues.Normalize(field.Type, fields.GetValueOrDefault(l.Field));
        var empty = actual is null || actual is string s && s.Length == 0;
        switch (l.Operator)
        {
            case "IS_EMPTY": return empty;
            case "IS_NOT_EMPTY": return !empty;
        }
        if (empty) return l.Operator is "NEQ" or "NOT_IN";
        if (l.Operator is "IN" or "NOT_IN")
        {
            var any = ((JsonArray)l.Value!).Any(x => Compare(field.Type, actual!, x!) == 0);
            return l.Operator == "IN" ? any : !any;
        }
        if (l.Operator == "CONTAINS")
            return actual!.ToString()!.Contains(l.Value!.GetValue<string>(), StringComparison.OrdinalIgnoreCase);
        var cmp = Compare(field.Type, actual!, l.Value!);
        return l.Operator switch
        {
            "EQ" => cmp == 0, "NEQ" => cmp != 0, "GT" => cmp > 0, "GTE" => cmp >= 0, "LT" => cmp < 0, "LTE" => cmp <= 0, _ => false,
        };
    }

    private static int Compare(string type, object actual, JsonNode expected) => type switch
    {
        AutomationFieldTypes.Number => ((decimal)actual).CompareTo(expected.GetValue<decimal>()),
        AutomationFieldTypes.Id => ((long)actual).CompareTo(expected.GetValue<long>()),
        AutomationFieldTypes.Date => ((DateOnly)actual).CompareTo(DateOnly.ParseExact(expected.GetValue<string>(), "yyyy-MM-dd", CultureInfo.InvariantCulture)),
        AutomationFieldTypes.Bool => ((bool)actual).CompareTo(expected.GetValue<bool>()),
        AutomationFieldTypes.Enum => string.Compare((string)actual, expected.GetValue<string>(), StringComparison.Ordinal),
        _ => string.Compare((string)actual, expected.GetValue<string>(), StringComparison.OrdinalIgnoreCase),
    };
}

/// <summary>Field values in one canonical form: string, decimal, long, DateOnly, bool (JSON round-trips of delayed facts included).</summary>
public static class AutomationValues
{
    private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");

    public static object? Normalize(string type, object? value)
    {
        if (value is null) return null;
        if (value is JsonElement je)
        {
            if (je.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) return null;
            value = je.ValueKind switch
            {
                JsonValueKind.String => je.GetString(),
                JsonValueKind.Number => je.GetDecimal(),
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                _ => je.GetRawText(),
            };
        }
        if (value is null) return null;
        try
        {
            return type switch
            {
                AutomationFieldTypes.Number => Convert.ToDecimal(value, CultureInfo.InvariantCulture),
                AutomationFieldTypes.Id => Convert.ToInt64(value, CultureInfo.InvariantCulture),
                AutomationFieldTypes.Bool => value is bool b ? b : bool.Parse(value.ToString()!),
                AutomationFieldTypes.Date => value switch
                {
                    DateOnly d => d,
                    DateTime dt => DateOnly.FromDateTime(dt),
                    _ => DateOnly.ParseExact(value.ToString()![..10], "yyyy-MM-dd", CultureInfo.InvariantCulture),
                },
                _ => value.ToString(),
            };
        }
        catch (Exception e) when (e is FormatException or InvalidCastException or OverflowException or ArgumentOutOfRangeException) { return null; }
    }

    /// <summary>How a value reads in a Vietnamese text: amounts with thousands separators, dates dd/MM/yyyy.</summary>
    public static string Format(string type, object? value) => Normalize(type, value) switch
    {
        null => "",
        decimal d => d.ToString("#,##0.##", Vi),
        DateOnly d => d.ToString("dd/MM/yyyy", Vi),
        bool b => b ? "có" : "không",
        var v => v.ToString() ?? "",
    };

    /// <summary>The fact's fields as JSON-safe values (dates as yyyy-MM-dd).</summary>
    public static Dictionary<string, object?> ForJson(AutomationTrigger trigger, IReadOnlyDictionary<string, object?> fields) =>
        trigger.Fields.ToDictionary(f => f.Key, f => Normalize(f.Type, fields.GetValueOrDefault(f.Key)) switch
        {
            DateOnly d => (object?)d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            var v => v,
        });
}

/// <summary>The only actions an automation can take (ADR-081). Nothing financial, no approval, no status change, no deletion – by design there is
/// no other action type to configure.</summary>
public static class AutomationActionTypes
{
    public const string SendMessage = "SEND_MESSAGE";
    public const string Notify = "NOTIFY";
    public const string CreateTask = "CREATE_TASK";
    /// <summary>ADR-096: set one whitelisted lead field (<see cref="AutomationSettableFields"/>); only on lead triggers.</summary>
    public const string SetField = "SET_FIELD";
    public static readonly IReadOnlyList<string> All = [SendMessage, Notify, CreateTask, SetField];
    public static readonly IReadOnlyList<string> Recipients = ["OWNER", "OWNER_MANAGER", "USER", "ROLE"];
    public static readonly IReadOnlyList<string> Assignees = ["OWNER", "USER"];
    public const int MaxActions = 5;
    public const int MaxDelayMinutes = 30 * 24 * 60;
}

/// <param name="Purpose">SEND_MESSAGE: SERVICE (customer care, consent purposes required for AUTOMATION_SERVICE) or MARKETING (only with a granted
/// purpose required for AUTOMATION_MARKETING).</param>
public sealed record AutomationAction(string Type, int DelayMinutes, string? Channel = null, string? SmsText = null, string? TemplateId = null,
    string? Purpose = null, string? Recipient = null, long? UserId = null, string? RoleCode = null, string? Title = null, string? Body = null,
    string? Subject = null, string? Content = null, int? DueInHours = null, string? Field = null, string? Value = null);

public static partial class AutomationActions
{
    [GeneratedRegex(@"\{([A-Za-z0-9_]+)\}")]
    private static partial Regex Placeholder();

    private static ValidationException Invalid(int i, string message) => ValidationException.For($"actions[{i}]", message);

    /// <summary>Validates the action list against the trigger: whitelisted types only, required texts, known placeholders, delay limits.</summary>
    public static IReadOnlyList<AutomationAction> Parse(JsonElement? json, AutomationTrigger trigger)
    {
        if (json is not { ValueKind: JsonValueKind.Array } arr || arr.GetArrayLength() == 0)
            throw ValidationException.For("actions", "Cần ít nhất một hành động.");
        if (arr.GetArrayLength() > AutomationActionTypes.MaxActions)
            throw ValidationException.For("actions", $"Tối đa {AutomationActionTypes.MaxActions} hành động.");
        var list = new List<AutomationAction>();
        var i = 0;
        foreach (var e in arr.EnumerateArray())
        {
            if (e.ValueKind != JsonValueKind.Object) throw Invalid(i, "Hành động là một đối tượng.");
            string? S(string name) => e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(p.GetString())
                ? p.GetString()!.Trim() : null;
            int? N(string name) => e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.Number && p.TryGetInt32(out var n) ? n : null;
            long? L(string name) => e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.Number && p.TryGetInt64(out var n) ? n : null;
            var type = (S("type") ?? "").ToUpperInvariant();
            if (!AutomationActionTypes.All.Contains(type))
                throw new BusinessRuleException("AUTOMATION_ACTION_NOT_ALLOWED",
                    $"Hành động '{type}' không có trong danh mục cho phép (gửi tin, thông báo, tạo việc cần làm, đặt trường trong danh sách trắng).");
            var delay = N("delayMinutes") ?? 0;
            if (delay < 0 || delay > AutomationActionTypes.MaxDelayMinutes) throw Invalid(i, "Thời gian chờ từ 0 đến 30 ngày.");
            AutomationAction action;
            switch (type)
            {
                case AutomationActionTypes.SendMessage:
                {
                    if (!trigger.HasCustomer) throw Invalid(i, "Sự kiện này không gắn với khách hàng nên không gửi tin được.");
                    var channel = (S("channel") ?? "").ToUpperInvariant();
                    if (channel is not (MessageChannels.Sms or MessageChannels.Zalo)) throw Invalid(i, "Kênh SMS hoặc ZALO.");
                    var purpose = (S("purpose") ?? "SERVICE").ToUpperInvariant();
                    if (purpose is not ("SERVICE" or "MARKETING")) throw Invalid(i, "Mục đích SERVICE hoặc MARKETING.");
                    var sms = S("smsText");
                    var template = S("templateId");
                    if (channel == MessageChannels.Sms && (sms is null || sms.Length > 612)) throw Invalid(i, "Nội dung SMS 1–612 ký tự (đúng mẫu brandname đã đăng ký).");
                    if (channel == MessageChannels.Zalo && (template is null || template.Length > 100)) throw Invalid(i, "Nhập mã mẫu ZNS đã được Zalo duyệt.");
                    CheckPlaceholders(i, sms, trigger, customer: true);
                    action = new(type, delay, Channel: channel, SmsText: channel == MessageChannels.Sms ? sms : null,
                        TemplateId: channel == MessageChannels.Zalo ? template : null, Purpose: purpose);
                    break;
                }
                case AutomationActionTypes.Notify:
                {
                    var recipient = (S("recipient") ?? "").ToUpperInvariant();
                    if (!AutomationActionTypes.Recipients.Contains(recipient)) throw Invalid(i, "Người nhận: OWNER, OWNER_MANAGER, USER hoặc ROLE.");
                    if (recipient is "OWNER" or "OWNER_MANAGER" && !trigger.HasOwner) throw Invalid(i, "Sự kiện này không có người phụ trách.");
                    var userId = recipient == "USER" ? L("userId") ?? throw Invalid(i, "Chọn người nhận.") : (long?)null;
                    var role = recipient == "ROLE" ? S("roleCode")?.ToUpperInvariant() ?? throw Invalid(i, "Chọn vai trò nhận.") : null;
                    var title = S("title") ?? throw Invalid(i, "Nhập tiêu đề thông báo.");
                    var body = S("body");
                    if (title.Length > 200 || body is { Length: > 1000 }) throw Invalid(i, "Tiêu đề tối đa 200, nội dung tối đa 1000 ký tự.");
                    CheckPlaceholders(i, title, trigger, customer: false);
                    CheckPlaceholders(i, body, trigger, customer: false);
                    action = new(type, delay, Recipient: recipient, UserId: userId, RoleCode: role, Title: title, Body: body);
                    break;
                }
                case AutomationActionTypes.SetField:
                {
                    var field = (S("field") ?? "").ToUpperInvariant();
                    if (!AutomationSettableFields.All.Contains(field))
                        throw new BusinessRuleException("AUTOMATION_FIELD_NOT_ALLOWED",
                            $"Trường '{field}' không được phép đặt tự động. Chỉ: mức ưu tiên lead, thẻ lead, ghi chú hệ thống.");
                    if (trigger.EntityType != "crm.Lead") throw Invalid(i, "Đặt trường chỉ dùng cho sự kiện của lead.");
                    var value = S("value") ?? throw Invalid(i, "Nhập giá trị.");
                    switch (field)
                    {
                        case AutomationSettableFields.LeadPriority:
                            value = value.ToUpperInvariant();
                            if (!AutomationSettableFields.Priorities.Contains(value)) throw Invalid(i, "Mức ưu tiên: LOW, NORMAL, HIGH hoặc URGENT.");
                            break;
                        case AutomationSettableFields.LeadTag:
                            value = value.ToUpperInvariant();
                            if (value.Length > 50) throw Invalid(i, "Mã thẻ tối đa 50 ký tự (danh mục CRM_LEAD_TAG).");
                            break;
                        default:
                            if (value.Length > 1000) throw Invalid(i, "Ghi chú tối đa 1000 ký tự.");
                            CheckPlaceholders(i, value, trigger, customer: false);
                            break;
                    }
                    action = new(type, delay, Field: field, Value: value);
                    break;
                }
                default:
                {
                    if (!trigger.CanCreateTask) throw Invalid(i, "Sự kiện này không gắn với lead / khách hàng nên không tạo việc cần làm được.");
                    var assignee = (S("assignee") ?? "OWNER").ToUpperInvariant();
                    if (!AutomationActionTypes.Assignees.Contains(assignee)) throw Invalid(i, "Người làm: OWNER hoặc USER.");
                    if (assignee == "OWNER" && !trigger.HasOwner) throw Invalid(i, "Sự kiện này không có người phụ trách.");
                    var userId = assignee == "USER" ? L("userId") ?? throw Invalid(i, "Chọn người làm.") : (long?)null;
                    var subject = S("subject") ?? throw Invalid(i, "Nhập tiêu đề việc cần làm.");
                    var content = S("content");
                    if (subject.Length > 200 || content is { Length: > 2000 }) throw Invalid(i, "Tiêu đề tối đa 200, nội dung tối đa 2000 ký tự.");
                    var due = N("dueInHours") ?? 24;
                    if (due is < 1 or > 720) throw Invalid(i, "Hạn xử lý từ 1 đến 720 giờ.");
                    CheckPlaceholders(i, subject, trigger, customer: false);
                    CheckPlaceholders(i, content, trigger, customer: false);
                    action = new(type, delay, Recipient: assignee, UserId: userId, Subject: subject, Content: content, DueInHours: due);
                    break;
                }
            }
            list.Add(action);
            i++;
        }
        return list;
    }

    /// <summary>Placeholders must be fields of the trigger; {customer_name} only in a message to that customer.</summary>
    private static void CheckPlaceholders(int i, string? text, AutomationTrigger trigger, bool customer)
    {
        if (text is null) return;
        foreach (Match m in Placeholder().Matches(text))
        {
            var key = m.Groups[1].Value;
            if (key == "customer_name" && customer) continue;
            if (!trigger.Fields.Any(f => f.Key == key)) throw Invalid(i, $"Biến {{{key}}} không có trong sự kiện này.");
        }
    }

    /// <summary>Fills {key} placeholders with the formatted field values (unknown keys stay empty).</summary>
    public static string Render(string text, AutomationTrigger trigger, IReadOnlyDictionary<string, object?> fields, string? customerName = null) =>
        Placeholder().Replace(text, m =>
        {
            var key = m.Groups[1].Value;
            if (key == "customer_name") return customerName ?? "";
            var field = trigger.Fields.FirstOrDefault(f => f.Key == key);
            return field is null ? "" : AutomationValues.Format(field.Type, fields.GetValueOrDefault(key));
        });

    /// <summary>ZNS template data: every field formatted, plus the customer's name.</summary>
    public static Dictionary<string, string> TemplateData(AutomationTrigger trigger, IReadOnlyDictionary<string, object?> fields, string? customerName)
    {
        var data = trigger.Fields.ToDictionary(f => f.Key, f => AutomationValues.Format(f.Type, fields.GetValueOrDefault(f.Key)));
        data["customer_name"] = customerName ?? "";
        return data;
    }

    public static string ToJson(IReadOnlyList<AutomationAction> actions) => JsonSerializer.Serialize(actions, Json);

    public static IReadOnlyList<AutomationAction> FromJson(string json) => JsonSerializer.Deserialize<List<AutomationAction>>(json, Json) ?? [];

    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };
}
