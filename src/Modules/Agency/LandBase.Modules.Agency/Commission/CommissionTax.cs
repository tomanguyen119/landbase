using System.Text.Json;
using LandBase.Modules.Agency.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Modules.Agency.Commission;

public sealed record TaxParameterStatus(string RuleCode, string Name, bool Configured, long? VersionId, int? VersionNo, DateOnly? EffectiveFrom,
    DateOnly? EffectiveTo, string? ValueJson, string? LegalReference);

/// <summary>A rate in percent (0–100) – VAT expected rate also carries the tolerance (whole đồng) under which a difference is not reported.</summary>
internal sealed record RateValue(decimal RatePct, decimal ToleranceVnd);
/// <summary>An amount threshold; <c>Inclusive</c> = the threshold amount itself is "from the threshold" (≥) – both declared by the accountant.</summary>
internal sealed record ThresholdValue(decimal AmountVnd, bool Inclusive)
{
    public bool Reached(decimal amount) => Inclusive ? amount >= AmountVnd : amount > AmountVnd;
}

/// <summary>
/// Definitions and evaluators of the commission tax parameters (ADR-080). Code holds only the evaluators – never a rate, threshold or method
/// (ADR-005); the legal references in the descriptions are for the chief accountant to check against the original texts (doc 11 §1).
/// </summary>
public static class CommissionTax
{
    public const string DeferToRevenue = "DEFER_TO_REVENUE";
    public const string ExpenseImmediately = "EXPENSE_IMMEDIATELY";
    public static readonly string[] PayeeTypes = ["DOANH_NGHIEP", "CA_NHAN", "NHAN_VIEN"];

    private const string Note = ""","note":{"type":"string","maxLength":1000}""";
    internal const string VatSchema = """{"type":"object","additionalProperties":false,"required":["ratePct","toleranceVnd"],"properties":{"ratePct":{"type":"number","minimum":0,"maximum":100},"toleranceVnd":{"type":"integer","minimum":0}""" + Note + "}}";
    internal const string RateSchema = """{"type":"object","additionalProperties":false,"required":["ratePct"],"properties":{"ratePct":{"type":"number","minimum":0,"maximum":100}""" + Note + "}}";
    internal const string ThresholdSchema = """{"type":"object","additionalProperties":false,"required":["amountVnd","inclusive"],"properties":{"amountVnd":{"type":"integer","minimum":0},"inclusive":{"type":"boolean"}""" + Note + "}}";
    internal const string CostSchema = """{"type":"object","additionalProperties":false,"required":["method"],"properties":{"method":{"enum":["DEFER_TO_REVENUE","EXPENSE_IMMEDIATELY"]},"recognitionEvent":{"enum":["HANDOVER_COMPLETED"]}""" + Note + """},"if":{"properties":{"method":{"const":"DEFER_TO_REVENUE"}}},"then":{"required":["recognitionEvent"]}}""";

    public static IEnumerable<BusinessRuleDefinition> RuleDefinitions() =>
    [
        new(CommissionTaxRules.VatExpectedRate, "TAX", "Thuế suất GTGT dự kiến trên hóa đơn hoa hồng đại lý",
            "Chỉ dùng để đối chiếu: kế toán nhập số tiền và thuế GTGT đúng như hóa đơn của đại lý; lệch quá dung sai (đồng) thì cảnh báo, không tự sửa. " +
            "Căn cứ: Luật Thuế GTGT 2024, NĐ 181/2025, NĐ 174/2025 (KTT xác nhận 8% hay 10%, BQ-24). Chưa duyệt thì không ghi nhận được hóa đơn.",
            VatSchema, "LEGAL_ENTITY", AgencyModule.Code),
        new(CommissionTaxRules.PitWithholdRate, "TAX", "Tỷ lệ khấu trừ thuế TNCN trên hoa hồng trả cho cá nhân",
            "Cá nhân không ký HĐLĐ (hoặc HĐLĐ dưới 3 tháng): tổ chức chi trả khấu trừ theo tỷ lệ này mỗi lần chi từ ngưỡng. Căn cứ: Luật Thuế TNCN, " +
            "NĐ 253/2026 (KTT xác nhận). Chưa duyệt thì bảng kê của người nhận cá nhân không trình được.",
            RateSchema, "LEGAL_ENTITY", AgencyModule.Code),
        new(CommissionTaxRules.PitWithholdThreshold, "TAX", "Ngưỡng khấu trừ thuế TNCN mỗi lần chi hoa hồng cho cá nhân",
            "Số tiền mỗi lần chi (đồng) từ đó phải khấu trừ; inclusive = true nghĩa là đúng bằng ngưỡng cũng khấu trừ. 2 triệu hay 5 triệu theo giai đoạn do " +
            "KTT xác nhận (NĐ 253/2026). Cá nhân có cam kết hợp lệ của năm chi thì không khấu trừ.",
            ThresholdSchema, "LEGAL_ENTITY", AgencyModule.Code),
        new(CommissionTaxRules.PaymentNonCashThreshold, "TAX", "Ngưỡng thanh toán không dùng tiền mặt",
            "Khoản chi từ ngưỡng này (đồng) phải có chứng từ thanh toán không dùng tiền mặt để được khấu trừ thuế GTGT đầu vào / tính vào chi phí được trừ. " +
            "Ghi đã chi bằng tiền mặt từ ngưỡng thì bảng kê bị gắn cờ cảnh báo. Căn cứ: Luật Thuế GTGT 2024, NĐ 181/2025, NĐ 320/2025 (KTT xác nhận).",
            ThresholdSchema, "LEGAL_ENTITY", AgencyModule.Code),
        new(CommissionTaxRules.CostRecognition, "ACCOUNTING", "Phương án ghi nhận chi phí hoa hồng đại lý",
            "DEFER_TO_REVENUE: treo chi phí trả trước theo từng căn, phân bổ vào chi phí bán hàng khi căn được ghi nhận doanh thu (recognitionEvent = " +
            "HANDOVER_COMPLETED) hoặc khi giao dịch hủy; EXPENSE_IMMEDIATELY: ghi chi phí ngay khi bảng kê được duyệt. Tài khoản do kế toán khai báo ở " +
            "quy tắc định khoản (ADR-041). Đổi phương án giữa năm tài chính phải duyệt (nguyên tắc nhất quán – TT 99/2025, VAS 01). Chưa duyệt thì không " +
            "lập sự kiện hạch toán hoa hồng.",
            CostSchema, "LEGAL_ENTITY", AgencyModule.Code),
    ];

    internal static RateValue Rate(ResolvedRule r)
    {
        using var d = JsonDocument.Parse(r.ValueJson);
        var root = d.RootElement;
        return new RateValue(root.GetProperty("ratePct").GetDecimal(),
            root.TryGetProperty("toleranceVnd", out var t) && t.ValueKind == JsonValueKind.Number ? t.GetDecimal() : 0);
    }

    internal static ThresholdValue Threshold(ResolvedRule r)
    {
        using var d = JsonDocument.Parse(r.ValueJson);
        return new ThresholdValue(d.RootElement.GetProperty("amountVnd").GetDecimal(), d.RootElement.GetProperty("inclusive").GetBoolean());
    }

    /// <summary>The cost recognition method; anything this version does not implement is refused (no silent fallback).</summary>
    internal static string CostMethod(ResolvedRule r)
    {
        using var d = JsonDocument.Parse(r.ValueJson);
        var method = d.RootElement.TryGetProperty("method", out var m) ? m.GetString() : null;
        var ev = d.RootElement.TryGetProperty("recognitionEvent", out var e) ? e.GetString() : null;
        return method switch
        {
            ExpenseImmediately => ExpenseImmediately,
            DeferToRevenue when ev == "HANDOVER_COMPLETED" => DeferToRevenue,
            _ => throw new BusinessRuleException("AGY_COMMISSION_COST_RULE_UNSUPPORTED", "Phương án ghi nhận chi phí hoa hồng chưa được hỗ trợ."),
        };
    }

    /// <summary>Whole đồng, half away from zero (amounts are VND; the tax authority's own rounding applies to the declaration, not here).</summary>
    internal static decimal Vnd(decimal amount) => Math.Round(amount, 0, MidpointRounding.AwayFromZero);

    /// <summary>Rule codes a statement of this payee type depends on (shown as "chưa cấu hình thuế" while any is missing).</summary>
    internal static string[] Needed(string? payeeType) => payeeType switch
    {
        "DOANH_NGHIEP" => [CommissionTaxRules.VatExpectedRate, CommissionTaxRules.PaymentNonCashThreshold, CommissionTaxRules.CostRecognition],
        "CA_NHAN" => [CommissionTaxRules.PitWithholdRate, CommissionTaxRules.PitWithholdThreshold, CommissionTaxRules.PaymentNonCashThreshold,
            CommissionTaxRules.CostRecognition],
        "NHAN_VIEN" => [],
        _ => CommissionTaxRules.All,
    };
}

/// <summary>Status of the commission tax parameters of a legal entity on a date (the banner on the commission pages): never a default value.</summary>
public sealed class CommissionTaxParameters(ICurrentUser me, IPermissionChecker permissions, IBusinessRules rules, IClock clock)
{
    public async Task<IReadOnlyList<TaxParameterStatus>> StatusAsync(long? legalEntityId, DateOnly? onDate, CancellationToken ct = default)
    {
        permissions.Ensure(AgencyPermissions.CommissionView);
        var le = Input.Required(legalEntityId, "legalEntityId");
        if (!me.LegalEntityIds.Contains(le)) throw ValidationException.For("legalEntityId", "Pháp nhân không thuộc phạm vi làm việc.");
        var date = onDate ?? clock.BusinessToday;
        var names = CommissionTax.RuleDefinitions().ToDictionary(d => d.RuleCode, d => d.Name);
        var list = new List<TaxParameterStatus>();
        foreach (var code in CommissionTaxRules.All)
        {
            var r = await rules.ResolveAsync(code, new RuleScope(le), date, ct);
            list.Add(new TaxParameterStatus(code, names[code], r is not null, r?.VersionId, r?.VersionNo, r?.EffectiveFrom, r?.EffectiveTo, r?.ValueJson,
                r?.LegalReference));
        }
        return list;
    }
}
