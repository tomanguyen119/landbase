using System.Text;
using LandBase.Modules.Accounting.Contracts;
using LandBase.Modules.Accounting.Finance;
using LandBase.Platform.Rules.AdminUnits;
using Xunit;

namespace LandBase.UnitTests;

/// <summary>ADR-097: tolerance of the 3-way match, aging buckets of payables, bank statement reading (columns, dates, money, direction).</summary>
public sealed class FinanceUnitTests
{
    [Fact]
    public void Match_tolerance_is_exact_by_default_and_the_stricter_limit_applies()
    {
        Assert.Equal(0m, PayablesSettings.Default.Allowed(100_000_000m));
        Assert.Equal(2_000_000m, new PayablesSettings(2m, null, "WARN").Allowed(100_000_000m));
        Assert.Equal(500_000m, new PayablesSettings(2m, 500_000m, "WARN").Allowed(100_000_000m));
        Assert.Equal(500_000m, new PayablesSettings(null, 500_000m, "BLOCK").Allowed(1m));
        // unreadable / invalid stored values fall back to the safe default
        Assert.Equal(PayablesSettings.Default, PayablesSettings.Read("{\"matchTolerancePct\":150,\"budgetCheck\":\"WARN\"}"));
        Assert.Equal(PayablesSettings.Default, PayablesSettings.Read("not json"));
        Assert.Equal("BLOCK", PayablesSettings.Read("{\"budgetCheck\":\"BLOCK\"}").BudgetCheck);
    }

    [Fact]
    public void Payables_aging_uses_the_receivable_bucket_codes()
    {
        int[] t = [30, 60, 90, 180];
        Assert.Equal(["NOT_DUE", "D0_30", "D31_60", "D61_90", "D91_180", "D181_PLUS", "NO_DUE_DATE"], PayablesReportService.Codes(t));
        Assert.Equal("NO_DUE_DATE", PayablesReportService.Bucket(null, t));
        Assert.Equal("NOT_DUE", PayablesReportService.Bucket(0, t));
        Assert.Equal("D0_30", PayablesReportService.Bucket(30, t));
        Assert.Equal("D31_60", PayablesReportService.Bucket(31, t));
        Assert.Equal("D181_PLUS", PayablesReportService.Bucket(400, t));
    }

    [Theory]
    [InlineData("1.000.000", 1_000_000)]
    [InlineData("1,000,000", 1_000_000)]
    [InlineData("1 000 000 VND", 1_000_000)]
    [InlineData("1000000.00", 1_000_000)]
    [InlineData("-500,000", -500_000)]
    [InlineData("(500.000)", -500_000)]
    public void Statement_money_is_read_in_whole_dong(string text, long expected) =>
        Assert.Equal((decimal?)expected, StatementService.ParseMoney(text));

    [Fact]
    public void Statement_dates_accept_vietnamese_iso_and_excel_serial_dates()
    {
        Assert.Equal(new DateOnly(2026, 12, 18), StatementService.ParseDate("18/12/2026"));
        Assert.Equal(new DateOnly(2026, 12, 18), StatementService.ParseDate("2026-12-18"));
        Assert.Equal(new DateOnly(2026, 12, 18), StatementService.ParseDate("18/12/2026 09:15:00"));
        Assert.Equal(new DateOnly(2026, 12, 18), StatementService.ParseDate("46374"));
        Assert.Null(StatementService.ParseDate("hôm qua"));
        Assert.Null(StatementService.ParseMoney(""));
    }

    [Fact]
    public void Statement_columns_are_found_under_title_lines_with_debit_credit_or_a_signed_amount()
    {
        var csv = Encoding.UTF8.GetBytes("NGÂN HÀNG TMCP\nSao kê tài khoản\nNgày giao dịch;Diễn giải;Số tham chiếu;Ghi nợ;Ghi có;Số dư\n" +
            "18/12/2026;Chuyen tien NCC;FT1;110.000.000;;390.000.000\n18/12/2026;Lai;;;5.000.000;395.000.000\n;Tổng cộng;;110.000.000;5.000.000;\nxx/12;Sai;;1;;\n");
        var (lines, problems) = StatementService.Parse(AdminUnitFile.ReadCsv(csv));
        Assert.Equal(2, lines.Count);
        Assert.Equal(("OUT", 110_000_000m, "FT1", 390_000_000m), (lines[0].Direction, lines[0].Amount, lines[0].Reference, lines[0].Balance));
        Assert.Equal(("IN", 5_000_000m), (lines[1].Direction, lines[1].Amount));
        Assert.Equal(7, Assert.Single(problems).Line);   // unreadable date reported, totals line skipped

        var signed = Encoding.UTF8.GetBytes("Date,Description,Amount\n2026-12-18,Refund,-2000000\n2026-12-18,Deposit,3000000\n");
        var (s, _) = StatementService.Parse(AdminUnitFile.ReadCsv(signed));
        Assert.Equal(["OUT:2000000", "IN:3000000"], s.Select(x => $"{x.Direction}:{x.Amount:0}"));

        var (none, missing) = StatementService.Parse(AdminUnitFile.ReadCsv(Encoding.UTF8.GetBytes("a,b\n1,2\n")));
        Assert.Empty(none);
        Assert.Equal(0, Assert.Single(missing).Line);
    }
}
