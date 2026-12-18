using System.Globalization;
using System.Text.Json;
using LandBase.Modules.Property.Contracts;
using LandBase.SharedKernel;

namespace LandBase.Modules.Property;

/// <summary>Kinds of the facts a sales policy can test (03 §5.2).</summary>
public enum FactKind { Code, CodeArray, Number, Bool, Date }

/// <summary>
/// The policy language of 03 §5 (version "v": 1): declarative JSON only – no free expressions, no scripts, no table/SQL references.
/// <see cref="ParseCondition"/> / <see cref="ParseCalculation"/> validate when a policy is saved and again when it is submitted, and return the
/// tree the pure <see cref="PolicyEvaluator"/> runs. Every problem is reported with its JSON path (VALIDATION_ERROR).
/// </summary>
public static class SalesPolicyDsl
{
    public const int MaxDepth = 5;
    public const int MaxLeaves = 50;

    /// <summary>The fact catalogue (03 §5.2). Facts marked ⚠ there (employee, deal grouping) are listed but come from E2 sources.</summary>
    public static readonly IReadOnlyDictionary<string, FactKind> Facts = new Dictionary<string, FactKind>(StringComparer.Ordinal)
    {
        ["property.typeCode"] = FactKind.Code, ["property.typeCategory"] = FactKind.Code, ["property.subdivisionCode"] = FactKind.Code,
        ["property.subdivisionPath"] = FactKind.CodeArray, ["property.phaseCode"] = FactKind.Code, ["property.floorNo"] = FactKind.Code,
        ["property.direction"] = FactKind.Code, ["property.areaM2"] = FactKind.Number, ["property.netAreaM2"] = FactKind.Number,
        ["property.grossAreaM2"] = FactKind.Number, ["property.landAreaM2"] = FactKind.Number, ["property.listPriceExVat"] = FactKind.Number,
        ["plan.type"] = FactKind.Code, ["plan.code"] = FactKind.Code, ["customer.segment"] = FactKind.Code, ["customer.type"] = FactKind.Code,
        ["customer.isForeigner"] = FactKind.Bool, ["customer.isExistingBuyer"] = FactKind.Bool, ["customer.isEmployee"] = FactKind.Bool,
        ["channel"] = FactKind.Code, ["agency.partnerCode"] = FactKind.Code, ["date.quote"] = FactKind.Date, ["date.sign"] = FactKind.Date,
        ["deal.unitCount"] = FactKind.Number, ["deal.totalListPriceExVat"] = FactKind.Number, ["quotation.hasPolicy"] = FactKind.CodeArray,
        // ADR-083 (promotions): specific units, numeric floor for ranges, sales wave = price-list code, booking date, payment speed.
        ["property.code"] = FactKind.Code, ["property.floorNumber"] = FactKind.Number, ["priceList.code"] = FactKind.Code,
        ["date.hold"] = FactKind.Date, ["plan.pctDueWithinDays"] = FactKind.Number,
        // ADR-095 (BQ-176): "đặt cọc sớm" = the date the deposit was paid in full; before that it is provisional (the quote date) and the line is
        // marked conditional – the collection team checks it once the deposit is paid.
        ["date.deposit"] = FactKind.Date,
    };

    /// <summary>Facts whose value can be provisional (not known yet when quoting): a policy using one is applied as a conditional offer.</summary>
    public static string ProvisionalMarker(string fact) => fact + "#provisional";

    /// <summary>
    /// Facts that take a parameter (ADR-083): <c>plan.pctDueWithinDays</c> needs <c>"days"</c> – the cumulative % of the price ex VAT falling due
    /// within that many days of signing, read from the payment plan template (milestone / handover / certificate installments never count).
    /// </summary>
    public static readonly IReadOnlySet<string> DayParamFacts = new HashSet<string>(StringComparer.Ordinal) { "plan.pctDueWithinDays" };

    public static readonly IReadOnlySet<string> BenefitKinds = new HashSet<string>(StringComparer.Ordinal)
        { "GIFT", "INTEREST_SUPPORT", "MANAGEMENT_FEE_WAIVER", "OTHER" };

    public static readonly IReadOnlySet<string> Effects = new HashSet<string>(StringComparer.Ordinal) { "PRICE_REDUCTION", "NON_PRICE_BENEFIT", "PAYMENT_TERM" };
    public static readonly IReadOnlySet<string> CalcTypes = new HashSet<string>(StringComparer.Ordinal)
        { "PCT_OF_BASE", "FIXED_AMOUNT", "PER_M2", "TIERED", "MANUAL_BOUNDED", "PCT_OF_INSTALLMENT", "COMMITMENT" };
    public static readonly IReadOnlySet<string> Bases = new HashSet<string>(StringComparer.Ordinal) { "LIST_PRICE_EX_VAT", "RUNNING_PRICE_EX_VAT" };

    // ------------------------------------------------------------------ condition

    public static PolicyCondition ParseCondition(string? json, string field = "conditionJson")
    {
        var errors = new Errors(field);
        var root = Parse(json, errors);
        PolicyCondition result = PolicyCondition.True;
        if (root is { } r)
        {
            if (r.ValueKind != JsonValueKind.Object) errors.Add("$", "Phải là một đối tượng JSON.");
            else
            {
                CheckVersion(r, errors);
                var keys = r.EnumerateObject().Select(p => p.Name).Where(n => n != "v").ToList();
                if (keys.Count > 0)
                {
                    var leaves = 0;
                    var node = Node(r, "$", 1, errors, ref leaves, allowVersion: true);
                    if (node is not null) result = node;
                }
            }
        }
        errors.ThrowIfAny();
        return result;
    }

    private static PolicyCondition? Node(JsonElement e, string path, int depth, Errors errors, ref int leaves, bool allowVersion = false)
    {
        if (e.ValueKind != JsonValueKind.Object) { errors.Add(path, "Nút điều kiện phải là đối tượng."); return null; }
        if (depth > MaxDepth) { errors.Add(path, $"Điều kiện lồng quá {MaxDepth} cấp."); return null; }
        var props = e.EnumerateObject().Where(p => !(allowVersion && p.Name == "v")).ToList();
        var names = props.Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
        var leafNames = names.Where(n => n != "days").ToHashSet(StringComparer.Ordinal);
        if (names.SetEquals(["all"]) || names.SetEquals(["any"]))
        {
            var key = names.Single();
            var arr = e.GetProperty(key);
            if (arr.ValueKind != JsonValueKind.Array || arr.GetArrayLength() == 0) { errors.Add($"{path}.{key}", "Phải là mảng không rỗng."); return null; }
            var children = new List<PolicyCondition>();
            var i = 0;
            foreach (var c in arr.EnumerateArray())
            {
                var n = Node(c, $"{path}.{key}[{i++}]", depth + 1, errors, ref leaves);
                if (n is not null) children.Add(n);
            }
            return key == "all" ? new AllCondition(children) : new AnyCondition(children);
        }
        if (names.SetEquals(["not"]))
        {
            var n = Node(e.GetProperty("not"), $"{path}.not", depth + 1, errors, ref leaves);
            return n is null ? null : new NotCondition(n);
        }
        if (leafNames.SetEquals(["fact", "op", "value"]) || leafNames.SetEquals(["fact", "op"]))
        {
            if (++leaves > MaxLeaves) { errors.Add(path, $"Tối đa {MaxLeaves} điều kiện lá."); return null; }
            return Leaf(e, path, errors);
        }
        errors.Add(path, "Nút phải là {all:[…]}, {any:[…]}, {not:{…}} hoặc {fact, op, value}.");
        return null;
    }

    private static PolicyCondition? Leaf(JsonElement e, string path, Errors errors)
    {
        var factEl = e.GetProperty("fact");
        var opEl = e.GetProperty("op");
        if (factEl.ValueKind != JsonValueKind.String || !Facts.TryGetValue(factEl.GetString()!, out var kind))
        {
            errors.Add($"{path}.fact", "Dữ kiện không có trong danh mục 03 §5.2.");
            return null;
        }
        var fact = factEl.GetString()!;
        int? days = null;
        var hasDays = e.TryGetProperty("days", out var daysEl);
        if (DayParamFacts.Contains(fact))
        {
            if (!hasDays || daysEl.ValueKind != JsonValueKind.Number || !daysEl.TryGetInt32(out var dv) || dv is < 0 or > 3650)
                return Bad<PolicyCondition>(errors, $"{path}.days", "Dữ kiện này cần \"days\": số ngày kể từ ngày ký (0–3650).");
            days = dv;
        }
        else if (hasDays) return Bad<PolicyCondition>(errors, $"{path}.days", "Chỉ dùng \"days\" với plan.pctDueWithinDays.");
        var op = opEl.ValueKind == JsonValueKind.String ? opEl.GetString()! : "";
        var has = e.TryGetProperty("value", out var v);
        object? value;
        switch (op)
        {
            case "eq" or "ne":
                value = Scalar(v, kind, $"{path}.value", errors, has);
                break;
            case "in" or "nin":
                if (kind is FactKind.CodeArray or FactKind.Bool) return Bad<PolicyCondition>(errors, $"{path}.op", $"'{op}' không dùng cho dữ kiện kiểu {kind}.");
                value = Array(v, kind, $"{path}.value", errors, has);
                break;
            case "gt" or "gte" or "lt" or "lte":
                if (kind is not (FactKind.Number or FactKind.Date)) return Bad<PolicyCondition>(errors, $"{path}.op", $"'{op}' chỉ dùng cho số hoặc ngày.");
                value = Scalar(v, kind, $"{path}.value", errors, has);
                break;
            case "between":
                if (kind is not (FactKind.Number or FactKind.Date)) return Bad<PolicyCondition>(errors, $"{path}.op", "'between' chỉ dùng cho số hoặc ngày.");
                var arr = Array(v, kind, $"{path}.value", errors, has);
                if (arr is { Count: not 2 }) return Bad<PolicyCondition>(errors, $"{path}.value", "'between' cần đúng hai giá trị [từ, đến].");
                if (arr is { Count: 2 } && Compare(arr[0], arr[1]) > 0) return Bad<PolicyCondition>(errors, $"{path}.value", "Giá trị đầu lớn hơn giá trị sau.");
                value = arr;
                break;
            case "exists":
                if (!has || v.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) return Bad<PolicyCondition>(errors, $"{path}.value", "'exists' cần true hoặc false.");
                value = v.GetBoolean();
                break;
            case "containsAny":
                if (kind != FactKind.CodeArray) return Bad<PolicyCondition>(errors, $"{path}.op", "'containsAny' chỉ dùng cho dữ kiện mảng.");
                value = Array(v, FactKind.Code, $"{path}.value", errors, has);
                break;
            case "startsWith":
                if (kind != FactKind.Code) return Bad<PolicyCondition>(errors, $"{path}.op", "'startsWith' chỉ dùng cho mã.");
                value = Scalar(v, FactKind.Code, $"{path}.value", errors, has);
                break;
            default:
                return Bad<PolicyCondition>(errors, $"{path}.op", "Toán tử không hợp lệ (eq, ne, in, nin, gt, gte, lt, lte, between, exists, containsAny, startsWith).");
        }
        return value is null ? null : new LeafCondition(fact, kind, op, value, days);
    }

    private static object? Scalar(JsonElement v, FactKind kind, string path, Errors errors, bool has)
    {
        if (!has) return Bad<object>(errors, path, "Thiếu giá trị.");
        switch (kind)
        {
            case FactKind.Code or FactKind.CodeArray:
                if (v.ValueKind == JsonValueKind.String && v.GetString()!.Length is > 0 and <= 100) return v.GetString()!;
                return Bad<object>(errors, path, "Cần chuỗi mã (1–100 ký tự).");
            case FactKind.Number:
                if (v.ValueKind == JsonValueKind.Number && v.TryGetDecimal(out var d)) return d;
                return Bad<object>(errors, path, "Cần số.");
            case FactKind.Bool:
                if (v.ValueKind is JsonValueKind.True or JsonValueKind.False) return v.GetBoolean();
                return Bad<object>(errors, path, "Cần true/false.");
            case FactKind.Date:
                if (v.ValueKind == JsonValueKind.String
                    && DateOnly.TryParseExact(v.GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)) return date;
                return Bad<object>(errors, path, "Cần ngày dạng YYYY-MM-DD.");
            default:
                return Bad<object>(errors, path, "Kiểu không hỗ trợ.");
        }
    }

    private static List<object>? Array(JsonElement v, FactKind kind, string path, Errors errors, bool has)
    {
        if (!has || v.ValueKind != JsonValueKind.Array || v.GetArrayLength() == 0) { errors.Add(path, "Cần mảng không rỗng."); return null; }
        if (v.GetArrayLength() > 200) { errors.Add(path, "Tối đa 200 giá trị."); return null; }
        var list = new List<object>();
        var i = 0;
        foreach (var x in v.EnumerateArray())
        {
            var s = Scalar(x, kind, $"{path}[{i++}]", errors, true);
            if (s is not null) list.Add(s);
        }
        return list.Count == v.GetArrayLength() ? list : null;
    }

    // ------------------------------------------------------------------ calculation

    public static PolicyCalculation ParseCalculation(string? json, string field = "calculationJson")
    {
        var errors = new Errors(field);
        var root = Parse(json, errors);
        PolicyCalculation? result = null;
        if (root is { } r)
        {
            if (r.ValueKind != JsonValueKind.Object) errors.Add("$", "Phải là một đối tượng JSON.");
            else
            {
                CheckVersion(r, errors);
                result = Calculation(r, errors);
            }
        }
        errors.ThrowIfAny();
        return result!;
    }

    private static readonly HashSet<string> CalcKeys = new(StringComparer.Ordinal)
        { "v", "effect", "type", "base", "pct", "amount", "amountPerM2", "areaFact", "tierFact", "tiers", "min", "max", "cap", "description", "seqNo",
          "benefit", "quota", "displaySeqNo", "conditional", "conditionNote" };

    private static PolicyCalculation? Calculation(JsonElement r, Errors errors)
    {
        foreach (var p in r.EnumerateObject())
            if (!CalcKeys.Contains(p.Name)) errors.Add($"$.{p.Name}", "Trường không được hỗ trợ.");
        var effect = Str(r, "effect");
        if (effect is null || !Effects.Contains(effect)) { errors.Add("$.effect", "PRICE_REDUCTION, NON_PRICE_BENEFIT hoặc PAYMENT_TERM."); return null; }
        var type = Str(r, "type");
        var quota = Quota(r, errors);
        var benefit = Benefit(r, effect, type, errors);
        if (effect == "PAYMENT_TERM")
        {
            if (type is not null) errors.Add("$.type", "PAYMENT_TERM không tính tiền (bỏ trường type).");
            return new PolicyCalculation(effect, null, null, null, null, null, null, null, [], null, null, null, null, null, benefit, quota);
        }
        if (type is null || !CalcTypes.Contains(type))
        {
            errors.Add("$.type", "PCT_OF_BASE, FIXED_AMOUNT, PER_M2, TIERED, MANUAL_BOUNDED, PCT_OF_INSTALLMENT hoặc COMMITMENT.");
            return null;
        }
        if (type == "MANUAL_BOUNDED" && effect != "PRICE_REDUCTION") errors.Add("$.type", "MANUAL_BOUNDED chỉ dùng cho PRICE_REDUCTION.");
        if (type == "PCT_OF_INSTALLMENT" && effect != "PRICE_REDUCTION") errors.Add("$.type", "PCT_OF_INSTALLMENT chỉ dùng cho PRICE_REDUCTION.");
        if (type == "COMMITMENT" && effect != "NON_PRICE_BENEFIT") errors.Add("$.type", "COMMITMENT chỉ dùng cho NON_PRICE_BENEFIT (cam kết, không trả tiền).");
        short? seqNo = null;
        if (r.TryGetProperty("seqNo", out var seqEl))
        {
            if (type != "PCT_OF_INSTALLMENT") errors.Add("$.seqNo", "Chỉ dùng seqNo với PCT_OF_INSTALLMENT.");
            else if (seqEl.ValueKind != JsonValueKind.Number || !seqEl.TryGetInt16(out var sq) || sq <= 0) errors.Add("$.seqNo", "Số thứ tự đợt > 0.");
            else seqNo = sq;
        }
        var basis = Str(r, "base");
        var pct = Num(r, "pct", "$.pct", errors);
        var amount = Num(r, "amount", "$.amount", errors);
        var perM2 = Num(r, "amountPerM2", "$.amountPerM2", errors);
        var areaFact = Str(r, "areaFact");
        var tierFact = Str(r, "tierFact");
        var tiers = new List<PolicyTier>();
        decimal? min = null, max = null;
        string? manualUnit = null;

        void NeedBase()
        {
            if (basis is null || !Bases.Contains(basis)) errors.Add("$.base", "LIST_PRICE_EX_VAT hoặc RUNNING_PRICE_EX_VAT.");
        }
        void Only(params string[] allowed)
        {
            foreach (var k in new[] { "pct", "amount", "amountPerM2", "areaFact", "tierFact", "tiers", "min", "max" })
                if (r.TryGetProperty(k, out _) && !allowed.Contains(k)) errors.Add($"$.{k}", $"Không dùng với type {type}.");
        }

        switch (type)
        {
            case "PCT_OF_BASE":
                Only("pct");
                NeedBase();
                if (pct is not (> 0 and <= 100)) errors.Add("$.pct", "Tỷ lệ trong (0, 100].");
                break;
            case "FIXED_AMOUNT":
                Only("amount");
                if (amount is not > 0) errors.Add("$.amount", "Số tiền > 0.");
                break;
            case "PER_M2":
                Only("amountPerM2", "areaFact");
                if (perM2 is not > 0) errors.Add("$.amountPerM2", "Số tiền/m² > 0.");
                areaFact ??= "property.areaM2";
                if (!Facts.TryGetValue(areaFact, out var ak) || ak != FactKind.Number) errors.Add("$.areaFact", "Phải là dữ kiện số (diện tích).");
                break;
            case "TIERED":
                Only("tierFact", "tiers");
                if (tierFact is null || !Facts.TryGetValue(tierFact, out var tk) || tk != FactKind.Number) errors.Add("$.tierFact", "Phải là dữ kiện số.");
                tiers = Tiers(r, errors);
                if (tiers.Any(t => t.Pct is not null)) NeedBase();
                break;
            case "MANUAL_BOUNDED":
                Only("min", "max");
                (min, max, manualUnit) = Bounds(r, errors);
                break;
            case "PCT_OF_INSTALLMENT":
                // The value is pct of the principal ex VAT of installment seqNo (a PCT_OF_PRICE_EX_VAT line of the plan) at the running price.
                Only("pct");
                if (pct is not (> 0 and <= 100)) errors.Add("$.pct", "Tỷ lệ trong (0, 100].");
                if (!r.TryGetProperty("seqNo", out _)) errors.Add("$.seqNo", "Bắt buộc: số thứ tự đợt của mẫu lịch.");
                break;
            case "COMMITMENT":
                Only();
                if (benefit is null) errors.Add("$.benefit", "COMMITMENT cần benefit (INTEREST_SUPPORT, MANAGEMENT_FEE_WAIVER hoặc OTHER).");
                if (r.TryGetProperty("cap", out _)) errors.Add("$.cap", "Cam kết không có số tiền nên không có trần.");
                break;
        }
        if (type is "FIXED_AMOUNT" or "PER_M2" or "MANUAL_BOUNDED" or "PCT_OF_INSTALLMENT" or "COMMITMENT" && r.TryGetProperty("base", out _))
            errors.Add("$.base", $"type {type} không dùng base.");

        decimal? capAmount = null, capPct = null;
        if (r.TryGetProperty("cap", out var cap))
        {
            if (cap.ValueKind != JsonValueKind.Object) errors.Add("$.cap", "Phải là đối tượng {maxAmount?, maxPctOfList?}.");
            else
            {
                foreach (var p in cap.EnumerateObject())
                    if (p.Name is not ("maxAmount" or "maxPctOfList")) errors.Add($"$.cap.{p.Name}", "Trường không được hỗ trợ.");
                capAmount = Num(cap, "maxAmount", "$.cap.maxAmount", errors);
                capPct = Num(cap, "maxPctOfList", "$.cap.maxPctOfList", errors);
                if (capAmount is <= 0) errors.Add("$.cap.maxAmount", "> 0.");
                if (capPct is not null and not (> 0 and <= 100)) errors.Add("$.cap.maxPctOfList", "Trong (0, 100].");
            }
        }
        // ADR-095 (BQ-176): show / allocate the reduction against one installment (display only – the reduction stays on the total price), and
        // the "conditional offer" flag (e.g. "pay installment 2 on time"): the contract must allow the offer to be withdrawn on breach.
        short? displaySeqNo = null;
        if (r.TryGetProperty("displaySeqNo", out var ds))
        {
            if (effect != "PRICE_REDUCTION") errors.Add("$.displaySeqNo", "Chỉ dùng cho PRICE_REDUCTION.");
            else if (ds.ValueKind != JsonValueKind.Number || !ds.TryGetInt16(out var dsv) || dsv <= 0) errors.Add("$.displaySeqNo", "Số thứ tự đợt > 0.");
            else displaySeqNo = dsv;
        }
        var conditional = false;
        if (r.TryGetProperty("conditional", out var cf))
        {
            if (cf.ValueKind is JsonValueKind.True or JsonValueKind.False) conditional = cf.GetBoolean();
            else errors.Add("$.conditional", "true / false.");
        }
        var conditionNote = Str(r, "conditionNote");
        if (conditionNote is { Length: > 500 }) errors.Add("$.conditionNote", "Tối đa 500 ký tự.");
        if (conditionNote is not null && !conditional) errors.Add("$.conditionNote", "Chỉ dùng khi conditional = true.");
        return new PolicyCalculation(effect, type, basis, pct, amount, perM2, areaFact, tierFact, tiers, min, max, capAmount, capPct, manualUnit, benefit,
            quota, seqNo, displaySeqNo, conditional, conditionNote);
    }

    /// <summary>{"maxUnits"?, "maxAmount"?, "perCustomerMaxUnits"?, "perCustomerMaxAmount"?} – at least one (ADR-083).</summary>
    private static PromotionQuota? Quota(JsonElement r, Errors errors)
    {
        if (!r.TryGetProperty("quota", out var q)) return null;
        if (q.ValueKind != JsonValueKind.Object) { errors.Add("$.quota", "Phải là đối tượng {maxUnits?, maxAmount?, perCustomerMaxUnits?, perCustomerMaxAmount?}."); return null; }
        foreach (var p in q.EnumerateObject())
            if (p.Name is not ("maxUnits" or "maxAmount" or "perCustomerMaxUnits" or "perCustomerMaxAmount")) errors.Add($"$.quota.{p.Name}", "Trường không được hỗ trợ.");
        int? Int(string key)
        {
            if (!q.TryGetProperty(key, out var v)) return null;
            if (v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i) && i is >= 1 and <= 1_000_000) return i;
            errors.Add($"$.quota.{key}", "Số nguyên từ 1 đến 1.000.000.");
            return null;
        }
        var maxAmount = Num(q, "maxAmount", "$.quota.maxAmount", errors);
        var perCustomerAmount = Num(q, "perCustomerMaxAmount", "$.quota.perCustomerMaxAmount", errors);
        if (maxAmount is <= 0) errors.Add("$.quota.maxAmount", "> 0.");
        if (perCustomerAmount is <= 0) errors.Add("$.quota.perCustomerMaxAmount", "> 0.");
        var quota = new PromotionQuota(Int("maxUnits"), maxAmount, Int("perCustomerMaxUnits"), perCustomerAmount);
        if (!quota.Any) errors.Add("$.quota", "Cần ít nhất một giới hạn.");
        return quota;
    }

    /// <summary>{"kind", "description"?, "months"?, "maxRatePct"?, "maxLoanPctOfPrice"?} – only for NON_PRICE_BENEFIT (ADR-083).</summary>
    private static PromotionBenefit? Benefit(JsonElement r, string? effect, string? type, Errors errors)
    {
        if (!r.TryGetProperty("benefit", out var b)) return null;
        if (effect != "NON_PRICE_BENEFIT") { errors.Add("$.benefit", "benefit chỉ dùng cho NON_PRICE_BENEFIT."); return null; }
        if (b.ValueKind != JsonValueKind.Object) { errors.Add("$.benefit", "Phải là đối tượng."); return null; }
        foreach (var p in b.EnumerateObject())
            if (p.Name is not ("kind" or "description" or "months" or "maxRatePct" or "maxLoanPctOfPrice")) errors.Add($"$.benefit.{p.Name}", "Trường không được hỗ trợ.");
        var kind = Str(b, "kind");
        if (kind is null || !BenefitKinds.Contains(kind)) { errors.Add("$.benefit.kind", "GIFT, INTEREST_SUPPORT, MANAGEMENT_FEE_WAIVER hoặc OTHER."); return null; }
        var description = Str(b, "description");
        if (description is { Length: > 500 }) errors.Add("$.benefit.description", "Tối đa 500 ký tự.");
        int? months = null;
        if (b.TryGetProperty("months", out var m))
        {
            if (m.ValueKind == JsonValueKind.Number && m.TryGetInt32(out var mv) && mv is >= 1 and <= 600) months = mv;
            else errors.Add("$.benefit.months", "Số tháng từ 1 đến 600.");
        }
        var rate = Num(b, "maxRatePct", "$.benefit.maxRatePct", errors);
        var loan = Num(b, "maxLoanPctOfPrice", "$.benefit.maxLoanPctOfPrice", errors);
        if (rate is not null and not (> 0 and <= 100)) errors.Add("$.benefit.maxRatePct", "Trong (0, 100].");
        if (loan is not null and not (> 0 and <= 100)) errors.Add("$.benefit.maxLoanPctOfPrice", "Trong (0, 100].");
        switch (kind)
        {
            case "GIFT":
                if (string.IsNullOrWhiteSpace(description)) errors.Add("$.benefit.description", "Quà tặng cần mô tả.");
                if (type == "COMMITMENT") errors.Add("$.type", "Quà tặng cần giá trị khai báo (FIXED_AMOUNT / PCT_OF_BASE …), không dùng COMMITMENT.");
                if (months is not null || rate is not null || loan is not null) errors.Add("$.benefit", "Quà tặng không có months / maxRatePct / maxLoanPctOfPrice.");
                break;
            case "INTEREST_SUPPORT":
                if (months is null) errors.Add("$.benefit.months", "Bắt buộc: số tháng hỗ trợ lãi suất.");
                if (rate is null) errors.Add("$.benefit.maxRatePct", "Bắt buộc: lãi suất hỗ trợ tối đa (%/năm).");
                break;
            case "MANAGEMENT_FEE_WAIVER":
                if (months is null) errors.Add("$.benefit.months", "Bắt buộc: số tháng miễn phí quản lý.");
                if (rate is not null || loan is not null) errors.Add("$.benefit", "Miễn phí quản lý không có maxRatePct / maxLoanPctOfPrice.");
                break;
            default:
                if (string.IsNullOrWhiteSpace(description)) errors.Add("$.benefit.description", "Cần mô tả ưu đãi.");
                break;
        }
        return new PromotionBenefit(kind, description, months, rate, loan);
    }

    private static List<PolicyTier> Tiers(JsonElement r, Errors errors)
    {
        var list = new List<PolicyTier>();
        if (!r.TryGetProperty("tiers", out var arr) || arr.ValueKind != JsonValueKind.Array || arr.GetArrayLength() == 0)
        {
            errors.Add("$.tiers", "Cần mảng bậc không rỗng.");
            return list;
        }
        var i = 0;
        foreach (var t in arr.EnumerateArray())
        {
            var path = $"$.tiers[{i++}]";
            if (t.ValueKind != JsonValueKind.Object) { errors.Add(path, "Bậc phải là đối tượng."); continue; }
            foreach (var p in t.EnumerateObject())
                if (p.Name is not ("from" or "to" or "pct" or "amount" or "amountPerM2")) errors.Add($"{path}.{p.Name}", "Trường không được hỗ trợ.");
            var from = Num(t, "from", $"{path}.from", errors);
            var to = Num(t, "to", $"{path}.to", errors);
            var pct = Num(t, "pct", $"{path}.pct", errors);
            var amount = Num(t, "amount", $"{path}.amount", errors);
            var perM2 = Num(t, "amountPerM2", $"{path}.amountPerM2", errors);
            if (from is null) errors.Add($"{path}.from", "Bắt buộc.");
            if (to is not null && from is not null && to < from) errors.Add($"{path}.to", "to ≥ from.");
            if (new[] { pct, amount, perM2 }.Count(x => x is not null) != 1) errors.Add(path, "Mỗi bậc có đúng một trong pct, amount, amountPerM2.");
            if (pct is not null and not (> 0 and <= 100)) errors.Add($"{path}.pct", "Trong (0, 100].");
            if (amount is <= 0) errors.Add($"{path}.amount", "> 0.");
            if (perM2 is <= 0) errors.Add($"{path}.amountPerM2", "> 0.");
            if (from is not null) list.Add(new PolicyTier(from.Value, to, pct, amount, perM2));
        }
        var sorted = list.OrderBy(t => t.From).ToList();
        for (var k = 1; k < sorted.Count; k++)
            if (sorted[k - 1].To is null || sorted[k - 1].To >= sorted[k].From) errors.Add("$.tiers", "Các bậc chồng lấn nhau.");
        return sorted;
    }

    private static (decimal? Min, decimal? Max, string? Unit) Bounds(JsonElement r, Errors errors)
    {
        // {"min": {"pct": 0}, "max": {"pct": 3}} or {"min": {"amount": 0}, "max": {"amount": 50000000}} – same unit on both ends.
        string? unit = null;
        decimal? Read(string key)
        {
            if (!r.TryGetProperty(key, out var b) || b.ValueKind != JsonValueKind.Object) { errors.Add($"$.{key}", "Cần {pct} hoặc {amount}."); return null; }
            var props = b.EnumerateObject().ToList();
            if (props.Count != 1 || props[0].Name is not ("pct" or "amount") || props[0].Value.ValueKind != JsonValueKind.Number)
            {
                errors.Add($"$.{key}", "Cần đúng một trong {pct} hoặc {amount}.");
                return null;
            }
            if (unit is not null && unit != props[0].Name) errors.Add($"$.{key}", "min và max phải cùng đơn vị.");
            unit = props[0].Name;
            return props[0].Value.GetDecimal();
        }
        var min = Read("min");
        var max = Read("max");
        if (min is < 0) errors.Add("$.min", "≥ 0.");
        if (max is not null && min is not null && max < min) errors.Add("$.max", "max ≥ min.");
        if (max is <= 0) errors.Add("$.max", "> 0.");
        if (unit == "pct" && max is > 100) errors.Add("$.max", "≤ 100%.");
        return (min, max, unit);
    }

    // ------------------------------------------------------------------ helpers

    private static JsonElement? Parse(string? json, Errors errors)
    {
        if (string.IsNullOrWhiteSpace(json)) { errors.Add("$", "Bắt buộc."); return null; }
        if (json.Length > 20_000) { errors.Add("$", "Tối đa 20.000 ký tự."); return null; }
        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 32 });
            return doc.RootElement.Clone();
        }
        catch (JsonException)
        {
            errors.Add("$", "JSON không hợp lệ.");
            return null;
        }
    }

    private static void CheckVersion(JsonElement r, Errors errors)
    {
        if (!r.TryGetProperty("v", out var v) || v.ValueKind != JsonValueKind.Number || !v.TryGetInt32(out var n) || n != 1)
            errors.Add("$.v", "Bắt buộc \"v\": 1.");
    }

    private static string? Str(JsonElement e, string key) =>
        e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static decimal? Num(JsonElement e, string key, string path, Errors errors)
    {
        if (!e.TryGetProperty(key, out var v)) return null;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetDecimal(out var d)) return d;
        errors.Add(path, "Cần số.");
        return null;
    }

    private static T? Bad<T>(Errors errors, string path, string message) where T : class
    {
        errors.Add(path, message);
        return null;
    }

    internal static int Compare(object a, object b) => (a, b) switch
    {
        (decimal x, decimal y) => x.CompareTo(y),
        (DateOnly x, DateOnly y) => x.CompareTo(y),
        (string x, string y) => string.CompareOrdinal(x, y),
        (bool x, bool y) => x.CompareTo(y),
        _ => throw new InvalidOperationException("Incomparable values."),
    };

    private sealed class Errors(string field)
    {
        private readonly Dictionary<string, List<string>> _items = new(StringComparer.Ordinal);

        public void Add(string path, string message)
        {
            var key = path == "$" ? field : $"{field}{path[1..]}";
            if (!_items.TryGetValue(key, out var l)) _items[key] = l = [];
            l.Add(message);
        }

        public void ThrowIfAny()
        {
            if (_items.Count > 0)
                throw new ValidationException("Chính sách bán hàng không đúng ngôn ngữ quy tắc (03 §5).",
                    _items.ToDictionary(kv => kv.Key, kv => kv.Value.ToArray()));
        }
    }
}
