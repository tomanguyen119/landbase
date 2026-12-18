using System.Text;
using LandBase.Modules.Collection.Contracts;
using LandBase.Modules.Contract;
using LandBase.Modules.Property;
using LandBase.Modules.Property.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Rules.AdminUnits;
using LandBase.SharedKernel;

namespace LandBase.UnitTests;

/// <summary>ADR-094 – the real-estate expert's recommendations (BQ-187, BQ-197–BQ-204): the pure parts.</summary>
public sealed class ExpertReviewRecommendationTests
{
    private static PaymentLegalCaps Caps(decimal? depositMax = null, decimal? foreignMax = null, string basis = "PRICE_EX_VAT") =>
        new("COL_PAYMENT_CAPS", 1, 3, new DateOnly(2026, 1, 1), basis, 30, 70, 95, true, true, depositMax, foreignMax, "Luật KDBĐS 2023 – Điều 25");

    // 1 000 000 000 ex VAT + 10 % VAT: 30 % on signing, 40 % after 60 days, the remainder at handover, 5 % at the certificate.
    private static readonly CapItem[] Schedule =
    [
        new(1, "Ký HĐMB", "ON_SIGNING", "PRINCIPAL", 330_000_000m, 300_000_000m, 30_000_000m),
        new(2, "Sau 60 ngày", "DAYS_AFTER_SIGNING", "PRINCIPAL", 440_000_000m, 400_000_000m, 40_000_000m),
        new(3, "Bàn giao", "ON_HANDOVER", "PRINCIPAL", 275_000_000m, 250_000_000m, 25_000_000m),
        new(4, "Nhận sổ", "ON_CERTIFICATE", "PRINCIPAL", 55_000_000m, 50_000_000m, 5_000_000m),
    ];

    [Fact]
    public void Legal_caps_before_signing_pass_at_the_ceilings_and_use_the_foreign_invested_and_deposit_ceilings_when_configured()
    {
        var ok = PaymentLegalCapCheck.Check(Caps(), false, true, 1_000_000_000m, 100_000_000m, 50_000_000m, Schedule, false, false);
        Assert.True(ok.Passed);
        Assert.Equal(["FIRST", "BEFORE_HANDOVER", "BEFORE_CERTIFICATE"], ok.Limits.Select(l => l.Code).ToArray());   // no deposit ceiling configured
        Assert.Equal(70m, ok.Limits.Single(l => l.Code == "BEFORE_HANDOVER").Pct);

        // foreign-invested seller: the 50 % ceiling of the rule; a domestic seller keeps 70 %
        var foreign = PaymentLegalCapCheck.Check(Caps(foreignMax: 50), true, true, 1_000_000_000m, 100_000_000m, 0m, Schedule, false, false);
        var handover = foreign.Limits.Single(l => l.Code == "BEFORE_HANDOVER");
        Assert.Equal((false, 50m, 70m), (handover.Passed, handover.MaxPct, handover.Pct));
        Assert.True(PaymentLegalCapCheck.Check(Caps(foreignMax: 50), false, true, 1_000_000_000m, 100_000_000m, 0m, Schedule, false, false).Passed);
        Assert.True(PaymentLegalCapCheck.Check(Caps(), true, true, 1_000_000_000m, 100_000_000m, 0m, Schedule, false, false).Passed);   // not configured

        var deposit = PaymentLegalCapCheck.Check(Caps(depositMax: 5), false, true, 1_000_000_000m, 100_000_000m, 66_000_000m, Schedule, false, false);
        Assert.False(deposit.Limits.Single(l => l.Code == "DEPOSIT").Passed);
        var e = Assert.Throws<BusinessRuleException>(() => PaymentLegalCapCheck.ThrowIfExceeded(foreign));
        Assert.Equal("PMC_LEGAL_CAP_EXCEEDED", e.Code);
        Assert.Equal(["BEFORE_HANDOVER"], e.Details!["caps"]);
        Assert.Equal(["2"], e.Details["installments"]);   // the installment with which the total passes 50 %
        Assert.Contains("Điều 25", e.Details["legalReference"][0]);
    }

    [Fact]
    public void Legal_caps_after_signing_count_the_money_collected_and_report_when_it_alone_passes_the_new_price()
    {
        var rest = Schedule.Skip(2).ToArray();   // handover + certificate still to come
        // collected 700 m of a new price of 1 bn: exactly 70 % before handover
        Assert.True(PaymentLegalCapCheck.Check(Caps(), false, false, 1_000_000_000m, 100_000_000m, 770_000_000m, rest, false, false).Passed);
        // the price went down to 900 m: the money collected alone passes 70 %
        var lower = PaymentLegalCapCheck.Check(Caps(), false, false, 900_000_000m, 90_000_000m, 770_000_000m, rest, false, false);
        var handover = lower.Limits.Single(l => l.Code == "BEFORE_HANDOVER");
        Assert.Equal((false, true, (short?)null), (handover.Passed, handover.CollectedAlone, handover.BreachSeqNo));
        var e = Assert.Throws<BusinessRuleException>(() => PaymentLegalCapCheck.ThrowIfExceeded(lower));
        Assert.Equal(["COLLECTED", "3"], e.Details!["installments"]);   // before handover: already collected; before the certificate: with the handover installment
        Assert.Contains("COLLECTED_TO_DATE", e.Message);
        // the handover already happened: only the certificate ceiling is checked; the first payment is never re-checked after signing
        var afterHandover = PaymentLegalCapCheck.Check(Caps(), false, false, 900_000_000m, 90_000_000m, 770_000_000m, Schedule.Skip(3).ToArray(), true, false);
        Assert.Equal(["BEFORE_CERTIFICATE"], afterHandover.Limits.Select(l => l.Code).ToArray());
        Assert.True(afterHandover.Passed);
    }

    [Fact]
    public void Payment_caps_rule_reads_the_optional_legal_parameters()
    {
        var plain = PaymentScheduleCalculator.ParseCaps("""{"firstPaymentMaxPct":30,"beforeHandoverMaxPct":70,"beforeCertificateMaxPct":95,"depositCountsInFirst":true,"maintenanceFeeExcluded":true,"basis":"PRICE_EX_VAT"}""");
        Assert.Equal(((decimal?)null, (decimal?)null, (string?)null), (plain.DepositMaxPct, plain.ForeignInvestedBeforeHandoverMaxPct, plain.LegalReference));
        Assert.Equal(70m, plain.BeforeHandoverFor(true));
        var full = PaymentScheduleCalculator.ParseCaps("""{"firstPaymentMaxPct":30,"beforeHandoverMaxPct":70,"beforeCertificateMaxPct":95,"depositCountsInFirst":true,"maintenanceFeeExcluded":true,"basis":"PRICE_EX_VAT","depositMaxPct":5,"foreignInvestedBeforeHandoverMaxPct":50,"legalReference":"Luật KDBĐS 2023"}""");
        Assert.Equal((5m, 50m, "Luật KDBĐS 2023", 50m, 70m), (full.DepositMaxPct, full.ForeignInvestedBeforeHandoverMaxPct, full.LegalReference,
            full.BeforeHandoverFor(true), full.BeforeHandoverFor(false)));
    }

    [Fact]
    public void Price_formula_settings_default_to_the_recommendation_and_require_a_ceiling_for_a_price_above_list()
    {
        Assert.Equal(PriceFormulaSettings.Default, PriceFormulaSettings.Parse("{}"));
        Assert.Equal((false, false, true), (PriceFormulaSettings.Default.AllowAboveListPrice, PriceFormulaSettings.Default.CountInDiscountApprovalLimit,
            PriceFormulaSettings.Default.CountInTotalDiscountCap));
        var on = PriceFormulaSettings.Parse("""{"allowAboveListPrice":true,"maxAboveListPct":10,"surchargeAccounting":" Doanh thu bán hàng "}""");
        Assert.Equal((true, 10m, "Doanh thu bán hàng"), (on.AllowAboveListPrice, on.MaxAboveListPct, on.SurchargeAccounting));
        Assert.Equal("RULE_VALUE_INVALID", Assert.Throws<BusinessRuleException>(() => PriceFormulaSettings.Parse("""{"allowAboveListPrice":true}""")).Code);
        Assert.Equal("RULE_VALUE_INVALID", Assert.Throws<BusinessRuleException>(() => PriceFormulaSettings.Parse("""{"maxAboveListPct":0}""")).Code);
    }

    [Fact]
    public void Installments_falling_due_before_today_are_listed_as_overdue_at_once_with_their_grace()
    {
        var today = new DateOnly(2026, 12, 18);
        var lines = new[]
        {
            new ContractScheduleLine(3, "Đợt 3", "DAYS_AFTER_SIGNING", "PRINCIPAL", today.AddDays(-10), 5, 100m, 90m, 10m),
            new ContractScheduleLine(4, "Đợt 4", "DAYS_AFTER_SIGNING", "PRINCIPAL", today, 5, 100m, 90m, 10m),
            new ContractScheduleLine(5, "Bàn giao", "ON_HANDOVER", "PRINCIPAL", null, 0, 100m, 90m, 10m),
        };
        var overdue = PaymentMethodChangeService.OverdueAtOnce(lines, today);
        Assert.Equal([new PmcOverdueInstallment(3, "Đợt 3", today.AddDays(-10), 100m, 10, 5)], overdue);
    }

    [Fact]
    public void Admin_unit_import_count_checks_compare_the_file_with_the_decision_and_the_list_in_force()
    {
        const string csv = "Mã;Tên;Cấp;Mã TP\n01;Thành phố Hà Nội;Thành phố Trung ương;\n04;Tỉnh Cao Bằng;Tỉnh;\n00004;Phường Ba Đình;Phường;01\n00007;Xã Một;Xã;04\n";
        var (rows, errors) = AdminUnitFile.Read("ds.csv", Encoding.UTF8.GetBytes(csv));
        Assert.Empty(errors);
        AdminUnitCurrent[] current = [new("PROVINCE", "01", "Hà Nội", "Thành phố Hà Nội", "THANH_PHO_TRUNG_UONG", null)];
        var plan = AdminUnitFile.Plan(rows, 2, 3, current);
        var check = AdminUnitService.CountCheckOf(plan, 2, 3, current);
        Assert.Equal((2, true, 2, (bool?)false, 1, 0, false), (check.ProvinceCount, check.ProvinceCountOk, check.CommuneCount, check.CommuneCountOk,
            check.CurrentProvinceCount, check.CurrentCommuneCount, check.Passed));
        Assert.Equal((1, 1), (check.ByType.Single(t => t.UnitType == "TINH").Count, check.ByType.Single(t => t.UnitType == "THANH_PHO_TRUNG_UONG").CurrentCount));
        Assert.Equal((1, 1, 0), (check.ByType.Single(t => t.UnitType == "PHUONG").Count, check.ByType.Single(t => t.UnitType == "XA").Count,
            check.ByType.Single(t => t.UnitType == "DAC_KHU").Count));
        Assert.Null(AdminUnitService.CountCheckOf(plan, 2, null, current).CommuneCountOk);
    }

    [Fact]
    public void Deployment_mode_is_single_customer_unless_configured_as_multi_tenant_saas()
    {
        Assert.False(new DeploymentOptions().IsMultiTenantSaas);
        Assert.True(new DeploymentOptions { Mode = " multi_tenant_saas ", OperatorTenantCode = "OPS" }.IsMultiTenantSaas);
    }
}
