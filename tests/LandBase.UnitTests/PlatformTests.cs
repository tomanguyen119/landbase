using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.UnitTests;

public sealed class DataContextTests
{
    [Fact]
    public void Legal_entities_are_normalised_for_the_rls_predicate()
    {
        var c = DataContext.ForUser(1, 2, [5, 3, 5, 0, -1, 10]);
        Assert.Equal("3,5,10", c.LegalEntityIdsCsv);
    }

    [Fact]
    public void Too_many_legal_entities_are_refused() =>
        Assert.Throws<InvalidOperationException>(() => DataContext.ForUser(1, 2, Enumerable.Range(1, 401).Select(i => (long)i)));

    [Fact]
    public void The_context_of_a_scope_cannot_be_switched()
    {
        var acc = new ScopedDataContextAccessor();
        acc.Set(DataContext.ForUser(1, 2, [3]));
        acc.Set(DataContext.ForUser(1, 2, [3])); // same value is fine
        Assert.Throws<InvalidOperationException>(() => acc.Set(DataContext.ForUser(9, 2, [3])));
    }

    [Fact]
    public void An_unset_context_sees_nothing()
    {
        var c = new ScopedDataContextAccessor().Current;
        Assert.Null(c.TenantId);
        Assert.False(c.IsSystem);
        Assert.Empty(c.LegalEntityIds);
    }
}

public sealed class MigrationScriptTests
{
    [Fact]
    public void Scripts_are_embedded_ordered_and_unique()
    {
        var scripts = MigrationRunner.LoadScripts();
        Assert.True(scripts.Count >= 6);
        Assert.Equal(scripts.Select(s => s.Version).Order(), scripts.Select(s => s.Version));
        Assert.Equal(scripts.Count, scripts.Select(s => s.Version).Distinct().Count());
        Assert.All(scripts, s => Assert.Matches("^[0-9a-fA-F]{64}$", s.Checksum));
    }

    [Fact]
    public void Generated_and_hand_written_ranges_do_not_mix()
    {
        var v = MigrationRunner.LoadScripts().Select(s => s.Version).ToList();
        Assert.Contains(4, v);
        Assert.Contains(100, v);
        Assert.DoesNotContain(v, x => x is > 4 and < 100);
    }

    [Fact]
    public void Options_fail_fast_without_a_connection_string() =>
        Assert.Throws<InvalidOperationException>(() => new DatabaseOptions().Validate());
}

public sealed class SharedKernelTests
{
    [Theory]
    [InlineData(1234.5, 0, MoneyRoundingMode.AwayFromZero, 1235)]
    [InlineData(1234.5, 0, MoneyRoundingMode.ToEven, 1234)]
    [InlineData(1234.9, 0, MoneyRoundingMode.Down, 1234)]
    [InlineData(1234.1, 0, MoneyRoundingMode.Up, 1235)]
    [InlineData(-1234.1, 0, MoneyRoundingMode.Up, -1235)]
    public void Money_rounding_applies_the_given_policy(double value, int decimals, MoneyRoundingMode mode, double expected) =>
        Assert.Equal((decimal)expected, MoneyMath.Round((decimal)value, decimals, mode));

    [Fact]
    public void Business_date_is_vietnam_calendar_date()
    {
        var clock = new SystemClock();
        Assert.Equal(new DateOnly(2027, 1, 2), clock.ToBusinessDate(new DateTime(2027, 1, 1, 17, 0, 0, DateTimeKind.Utc)));
        Assert.Equal(new DateOnly(2027, 1, 1), clock.ToBusinessDate(new DateTime(2027, 1, 1, 16, 59, 59, DateTimeKind.Utc)));
    }

    [Fact]
    public void Missing_rule_error_is_422_with_the_rule_code()
    {
        var ex = new RuleNotConfiguredException("PRICE_ROUNDING", new DateOnly(2027, 1, 1));
        Assert.Equal(422, ex.StatusCode);
        Assert.Equal("RULE_NOT_CONFIGURED", ex.Code);
        Assert.Equal(["PRICE_ROUNDING"], ex.Details!["ruleCode"]);
    }
}

public sealed class PermissionDefaultTests
{
    [Fact]
    public void Without_authorization_everything_is_refused()
    {
        var p = new DenyAllPermissionChecker();
        Assert.False(p.Has(PlatformPermissions.RuleApprove));
        Assert.Throws<ForbiddenException>(() => p.Ensure(PlatformPermissions.RuleManage));
    }
}
