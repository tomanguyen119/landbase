using System.Globalization;
using LandBase.Modules.Property.Contracts;
using LandBase.SharedKernel;

namespace LandBase.Modules.Contract;

/// <summary>One installment still to be collected under the new method: gross amount (VAT included) and its ex-VAT principal.</summary>
public sealed record CapItem(short SeqNo, string Name, string TriggerType, string Component, decimal AmountDue, decimal PrincipalExVat, decimal Vat);

/// <summary>One legal ceiling checked on the new price: amount collected or to be collected before the stage, % of the basis, the ceiling.</summary>
/// <param name="BreachSeqNo">The first new installment with which the running total passes the ceiling; null when it already passes on the money
/// collected (<see cref="CollectedAlone"/>) or when it does not pass.</param>
public sealed record PmcCapLimit(string Code, decimal Amount, decimal Limit, decimal Pct, decimal MaxPct, bool Passed, short? BreachSeqNo,
    bool CollectedAlone);

/// <summary>The legal ceilings of a payment method change on the new price (ADR-094, BQ-187 / BQ-197).</summary>
public sealed record PmcCapCheck(string RuleCode, int RuleVersionNo, string Basis, decimal BasisAmount, bool ForeignInvestedSeller, string? LegalReference,
    IReadOnlyList<PmcCapLimit> Limits)
{
    public bool Passed => Limits.All(l => l.Passed);
}

/// <summary>
/// ADR-094 (BQ-187 / BQ-197): checks a payment method change against the legal collection ceilings (COL_PAYMENT_CAPS, parameters with effective
/// dates – no number here) computed on the NEW contract value:
///  • before signing: the deposit (depositMaxPct when configured), the first payment including the deposit, and the totals before handover /
///    before the certificate of the new quotation schedule (the deposit is inside its first installments);
///  • after signing: money collected + new installments falling due before handover ≤ the before-handover ceiling (the foreign-invested ceiling
///    when the seller has foreign investment and the rule has one) – unless the handover already happened; money collected + new installments
///    before the certificate ≤ the before-certificate ceiling. The first-payment ceiling no longer applies (the first payment is behind us).
/// Money collected alone above a ceiling of the new price (the new price went down) is reported as such (<see cref="PmcCapLimit.CollectedAlone"/>).
/// Pure – unit-testable.
/// </summary>
public static class PaymentLegalCapCheck
{
    public const string Deposit = "DEPOSIT", First = "FIRST", BeforeHandover = "BEFORE_HANDOVER", BeforeCertificate = "BEFORE_CERTIFICATE";

    public static PmcCapCheck Check(PaymentLegalCaps caps, bool foreignInvested, bool beforeSigning, decimal newNetExVat, decimal newVat,
        decimal collected, IReadOnlyList<CapItem> items, bool handoverDone, bool certificateDone)
    {
        var exBasis = caps.Basis == "PRICE_EX_VAT";
        var basis = exBasis ? newNetExVat : newNetExVat + newVat;
        var exShare = newNetExVat + newVat == 0 ? 1m : newNetExVat / (newNetExVat + newVat);
        // amounts compared at 1/10 000 VND: an ex-VAT share of a gross amount is a repeating fraction
        static decimal R(decimal v) => Math.Round(v, 4, MidpointRounding.AwayFromZero);
        decimal Amt(CapItem i)
        {
            if (i.Component == "MAINTENANCE_FEE") return exBasis || caps.MaintenanceFeeExcluded ? 0m : i.AmountDue;
            if (i.Component is not ("PRINCIPAL" or "DEPOSIT")) return 0m;
            return exBasis ? R(i.AmountDue * exShare) : i.AmountDue;
        }
        var credit = exBasis ? R(collected * exShare) : collected;
        var ordered = items.OrderBy(i => i.SeqNo).ToList();
        // running total = start + the counted installments in order; never below the money already collected (floor)
        PmcCapLimit Limit(string code, decimal maxPct, Func<CapItem, bool> counts, decimal start, decimal floor)
        {
            var limit = R(basis * maxPct / 100m);
            var alone = floor > limit;
            var running = start;
            short? breach = null;
            foreach (var i in ordered.Where(counts))
            {
                running += Amt(i);
                if (breach is null && !alone && running > limit) breach = i.SeqNo;
            }
            running = Math.Max(running, floor);
            var passed = running <= limit;
            var pct = basis == 0 ? 0 : Math.Round(running / basis * 100m, 4, MidpointRounding.AwayFromZero);
            return new PmcCapLimit(code, running, limit, pct, maxPct, passed, passed || alone ? null : breach, !passed && alone);
        }
        static bool PreHandover(CapItem i) => i.TriggerType is not ("ON_HANDOVER" or "ON_CERTIFICATE");
        static bool PreCertificate(CapItem i) => i.TriggerType != "ON_CERTIFICATE";
        var limits = new List<PmcCapLimit>();
        var handoverMax = foreignInvested && caps.ForeignInvestedBeforeHandoverMaxPct is { } f ? f : caps.BeforeHandoverMaxPct;
        if (beforeSigning)
        {
            // Before signing the money collected is the deposit; the schedule of the new quotation already contains it in its first installments.
            if (caps.DepositMaxPct is { } dmax) limits.Add(Limit(Deposit, dmax, _ => false, 0m, credit));
            limits.Add(Limit(First, caps.FirstPaymentMaxPct, i => i.TriggerType == "ON_SIGNING", 0m, caps.DepositCountsInFirst ? credit : 0m));
            limits.Add(Limit(BeforeHandover, handoverMax, PreHandover, 0m, credit));
            limits.Add(Limit(BeforeCertificate, caps.BeforeCertificateMaxPct, PreCertificate, 0m, credit));
        }
        else
        {
            if (!handoverDone) limits.Add(Limit(BeforeHandover, handoverMax, PreHandover, credit, credit));
            if (!certificateDone) limits.Add(Limit(BeforeCertificate, caps.BeforeCertificateMaxPct, PreCertificate, credit, credit));
        }
        return new PmcCapCheck(caps.RuleCode, caps.RuleVersionNo, caps.Basis, basis, foreignInvested, caps.LegalReference, limits);
    }

    /// <summary>PMC_LEGAL_CAP_EXCEEDED naming every ceiling passed: the stage, the % reached, the ceiling and the installment (or the money
    /// already collected) that passes it.</summary>
    public static void ThrowIfExceeded(PmcCapCheck check)
    {
        if (check.Passed) return;
        string Stage(string code) => code switch
        {
            Deposit => "tiền cọc", First => "đợt thanh toán đầu (gồm cọc)", BeforeHandover => "tổng thu trước bàn giao",
            _ => "tổng thu trước khi cấp giấy chứng nhận",
        };
        var failed = check.Limits.Where(l => !l.Passed).ToList();
        var parts = failed.Select(l => $"{Stage(l.Code)} {l.Pct.ToString("0.##", CultureInfo.InvariantCulture)}% > trần {l.MaxPct.ToString("0.##", CultureInfo.InvariantCulture)}%"
            + (l.CollectedAlone ? " (chỉ riêng số đã thu)" : l.BreachSeqNo is { } s ? $" (từ đợt {s})" : ""));
        var collectedAlone = failed.Any(l => l.CollectedAlone);
        var message = $"Phương thức mới vượt trần thu tiền theo luật trên giá trị hợp đồng mới: {string.Join("; ", parts)}"
            + (check.LegalReference is { Length: > 0 } r ? $" – căn cứ: {r}" : "") + $" ({check.RuleCode} v{check.RuleVersionNo})."
            + (collectedAlone
                ? " Số tiền khách đã trả đã vượt trần của giá mới: nên cấu hình công thức chỉ ưu đãi trên phần chưa thanh toán "
                  + "(ví dụ GIA_MOI = DA_THU + (GIA_CU − DA_THU) × (1 − TY_LE_CK), biến hệ thống TRANSACTION.COLLECTED_TO_DATE); hoàn tiền là quy trình riêng."
                : "");
        var details = new Dictionary<string, string[]>
        {
            ["caps"] = failed.Select(l => l.Code).ToArray(),
            ["pct"] = failed.Select(l => l.Pct.ToString("0.####", CultureInfo.InvariantCulture)).ToArray(),
            ["maxPct"] = failed.Select(l => l.MaxPct.ToString("0.####", CultureInfo.InvariantCulture)).ToArray(),
            ["installments"] = failed.Select(l => l.CollectedAlone ? "COLLECTED" : l.BreachSeqNo?.ToString(CultureInfo.InvariantCulture) ?? "").ToArray(),
        };
        if (check.LegalReference is { Length: > 0 } lr) details["legalReference"] = [lr];
        throw new BusinessRuleException("PMC_LEGAL_CAP_EXCEEDED", message, details);
    }
}
