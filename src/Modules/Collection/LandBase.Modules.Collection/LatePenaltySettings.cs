using System.Text.Json;
using LandBase.Platform.Abstractions;

namespace LandBase.Modules.Collection;

/// <summary>
/// COL_LATE_PENALTY_SETTINGS (ADR-095, BQ-175) – per business (legal entity / project), through the maker-checker of business rules; not configured ⇒
/// the expert's recommended defaults below (pending sign-off by legal counsel and the chief accountant):
/// <list type="bullet">
/// <item><c>basis</c> INSTALLMENT_INC_VAT (default: the amount the customer owes for the installment, VAT included) or INSTALLMENT_EX_VAT (the
/// installment's principal share before VAT).</item>
/// <item><c>allowDepositComponent</c> / <c>allowMaintenanceFeeComponent</c> false (default): a new policy may not charge late interest on the
/// deposit or the maintenance fund – legal counsel turns them on when the signed contract has such a clause. Approved policies keep what they
/// were approved with.</item>
/// <item><c>rounding</c> DOWN (default, in the customer's favour), HALF_UP or UP – to whole đồng.</item>
/// </list>
/// The payment date is always the date the money reached the seller (pay.ReceiptVoucher.ReceivedDate = the bank credit date of a transfer,
/// the receipt date of cash). Grace counts from the installment's due date.
/// </summary>
public sealed record LatePenaltySettings(string Basis, bool AllowDepositComponent, bool AllowMaintenanceFeeComponent, string Rounding,
    long? RuleVersionId = null, int? RuleVersionNo = null)
{
    public const string RuleCode = "COL_LATE_PENALTY_SETTINGS";
    public const string IncVat = "INSTALLMENT_INC_VAT";
    public const string ExVat = "INSTALLMENT_EX_VAT";
    public static readonly LatePenaltySettings Default = new(IncVat, false, false, "DOWN");

    public const string Schema =
        """{"type":"object","additionalProperties":false,"required":["basis","allowDepositComponent","allowMaintenanceFeeComponent","rounding"],"properties":{"basis":{"enum":["INSTALLMENT_INC_VAT","INSTALLMENT_EX_VAT"]},"allowDepositComponent":{"type":"boolean"},"allowMaintenanceFeeComponent":{"type":"boolean"},"rounding":{"enum":["DOWN","HALF_UP","UP"]},"note":{"type":"string","maxLength":1000}}}""";

    public static BusinessRuleDefinition Definition => new(RuleCode, "COLLECTION", "Thiết lập tính lãi / phạt chậm thanh toán",
        "Cơ sở tính (số tiền đợt gồm VAT hoặc phần chưa VAT), có cho chính sách tính trên tiền cọc / kinh phí bảo trì không, cách làm tròn đến đồng. " +
        "Chưa cấu hình: gồm VAT, không tính trên cọc và kinh phí bảo trì, làm tròn xuống (khuyến nghị chuyên gia BQ-175, chờ pháp chế / KTT xác nhận). " +
        "Ngày thanh toán là ngày tiền về tài khoản bên bán (ngày báo có) hoặc ngày phiếu thu tiền mặt; ân hạn tính từ ngày đến hạn của đợt.",
        Schema, "LEGAL_ENTITY,PROJECT", CollectionModule.Code, BlockingWhenMissing: false);

    public static LatePenaltySettings From(ResolvedRule? rule)
    {
        if (rule is null) return Default;
        using var d = JsonDocument.Parse(rule.ValueJson);
        var r = d.RootElement;
        return new LatePenaltySettings(r.GetProperty("basis").GetString()!, r.GetProperty("allowDepositComponent").GetBoolean(),
            r.GetProperty("allowMaintenanceFeeComponent").GetBoolean(), r.GetProperty("rounding").GetString()!, rule.VersionId, rule.VersionNo);
    }

    /// <summary>Whole đồng by the configured mode.</summary>
    public decimal Round(decimal amount) => Rounding switch
    {
        "UP" => Math.Ceiling(amount),
        "HALF_UP" => Math.Round(amount, 0, MidpointRounding.AwayFromZero),
        _ => Math.Floor(amount),
    };

    /// <summary>Share of an installment counted by the basis: 1 for VAT-inclusive; the principal share for ex-VAT (installments without a VAT split
    /// – deposit, fees – count in full).</summary>
    public decimal Factor(decimal principalExVat, decimal vatAmount) =>
        Basis == ExVat && vatAmount > 0 && principalExVat > 0 ? principalExVat / (principalExVat + vatAmount) : 1m;
}
