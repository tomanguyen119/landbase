using System.Text.Json;
using LandBase.Platform.Abstractions;

namespace LandBase.Modules.Agency.Commission;

/// <summary>
/// AGY_COMMISSION_SETTINGS (ADR-095, BQ-173) – per legal entity, through the maker-checker of business rules; not configured ⇒ the expert's
/// recommendation: <c>volumeCountBy</c> POLICY_CODE – the period volume that sets the tier counts every deal of the same policy code (all versions)
/// of the partner, so a new version in the middle of a period does not reset the agency's volume; POLICY_VERSION keeps the earlier behaviour (each
/// version counts its own deals). Tiers of a period already in an APPROVED / PAID statement are never recalculated (no adjustment line).
/// </summary>
public sealed record CommissionSettings(string VolumeCountBy, long? RuleVersionId = null)
{
    public const string RuleCode = "AGY_COMMISSION_SETTINGS";
    public const string ByCode = "POLICY_CODE";
    public const string ByVersion = "POLICY_VERSION";
    public static readonly CommissionSettings Default = new(ByCode);

    public const string Schema =
        """{"type":"object","additionalProperties":false,"required":["volumeCountBy"],"properties":{"volumeCountBy":{"enum":["POLICY_CODE","POLICY_VERSION"]},"note":{"type":"string","maxLength":1000}}}""";

    public static BusinessRuleDefinition Definition => new(RuleCode, "SALES", "Thiết lập tính sản lượng hoa hồng đại lý",
        "Sản lượng xét bậc tính theo mã chính sách (gộp mọi phiên bản – mặc định) hay theo từng phiên bản. Kỳ đã có bảng kê duyệt / đã chi không tính lại bậc. " +
        "Đổi căn chỉ tính một giao dịch. Khuyến nghị chuyên gia BQ-173.",
        Schema, "LEGAL_ENTITY", AgencyModule.Code, BlockingWhenMissing: false);

    public static CommissionSettings From(ResolvedRule? rule)
    {
        if (rule is null) return Default;
        using var d = JsonDocument.Parse(rule.ValueJson);
        return new CommissionSettings(d.RootElement.GetProperty("volumeCountBy").GetString()!, rule.VersionId);
    }
}

/// <summary>
/// AGY_COMMISSION_ACCOUNTING_SETTINGS (ADR-095, BQ-177) – per legal entity; defaults are the expert's recommendation, PENDING the chief accountant:
/// <list type="bullet">
/// <item><c>swapDeferredBalance</c> TRANSFER_TO_NEW_UNIT (default): on a unit swap the deferred commission (242) left on the old unit moves to the
/// new unit through a COMMISSION_RECOGNITION / SWAP_TRANSFER event (a journal draft for people to post, ADR-041 – never a silent posting);
/// KEEP_ON_OLD_UNIT leaves it where it is (earlier behaviour).</item>
/// <item><c>unallocatedBonus</c> ALLOCATE_BY_NET_PRICE (default): a target bonus not tied to a unit is spread over the units sold in its period in
/// proportion to their net price before VAT; KEEP_UNALLOCATED keeps one DEFER_UNALLOCATED event (earlier behaviour).</item>
/// </list>
/// </summary>
public sealed record CommissionAccountingSettings(string SwapDeferredBalance, string UnallocatedBonus, long? RuleVersionId = null)
{
    public const string RuleCode = "AGY_COMMISSION_ACCOUNTING_SETTINGS";
    public const string Transfer = "TRANSFER_TO_NEW_UNIT";
    public const string Keep = "KEEP_ON_OLD_UNIT";
    public const string Allocate = "ALLOCATE_BY_NET_PRICE";
    public const string KeepUnallocated = "KEEP_UNALLOCATED";
    public static readonly CommissionAccountingSettings Default = new(Transfer, Allocate);

    public const string Schema =
        """{"type":"object","additionalProperties":false,"required":["swapDeferredBalance","unallocatedBonus"],"properties":{"swapDeferredBalance":{"enum":["TRANSFER_TO_NEW_UNIT","KEEP_ON_OLD_UNIT"]},"unallocatedBonus":{"enum":["ALLOCATE_BY_NET_PRICE","KEEP_UNALLOCATED"]},"note":{"type":"string","maxLength":1000}}}""";

    public static BusinessRuleDefinition Definition => new(RuleCode, "TAX", "Thiết lập hạch toán hoa hồng đại lý (đổi căn, thưởng chung)",
        "Đổi căn: chuyển số dư hoa hồng chờ phân bổ (242) của căn cũ sang căn mới (mặc định) hay giữ ở căn cũ. Thưởng chỉ tiêu không gắn căn: phân bổ theo giá " +
        "bán thuần chưa VAT của các căn trong kỳ (mặc định) hay để chung. Chỉ tạo sự kiện kế toán để lập bút toán nháp, không tự ghi sổ. Chờ KTT xác nhận (BQ-177).",
        Schema, "LEGAL_ENTITY", AgencyModule.Code, BlockingWhenMissing: false);

    public static CommissionAccountingSettings From(ResolvedRule? rule)
    {
        if (rule is null) return Default;
        using var d = JsonDocument.Parse(rule.ValueJson);
        var r = d.RootElement;
        return new CommissionAccountingSettings(r.GetProperty("swapDeferredBalance").GetString()!, r.GetProperty("unallocatedBonus").GetString()!,
            rule.VersionId);
    }
}
