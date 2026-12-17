using LandBase.Modules.Collection;
using LandBase.SharedKernel;

namespace LandBase.UnitTests;

/// <summary>M12 allocation (ADR-021): the COL_ALLOCATION_ORDER value is read strictly and the plan follows it, never more than it allows.</summary>
public sealed class CollectionAllocationTests
{
    private static readonly DateOnly Today = new(2026, 12, 17);
    private static readonly AllocationOrder Principal = new(AllocationOrder.DueDateThenSeq, ["PRINCIPAL"], AllowPrepayment: false);

    private static OpenInstallment I(long id, short seq, string status, int dueInDays, decimal outstanding, string component = "PRINCIPAL") =>
        new(id, seq, component, Today.AddDays(dueInDays), status, outstanding);

    [Fact]
    public void Rule_value_parses_and_refuses_what_is_not_implemented()
    {
        var r = AllocationOrder.Parse("""{"order":"DUE_DATE_THEN_SEQ","components":["PRINCIPAL","OTHER"],"allowPrepayment":true}""");
        Assert.Equal(["PRINCIPAL", "OTHER"], r.Components);
        Assert.True(r.AllowPrepayment);
        Assert.Equal("COL_ALLOCATION_ORDER_UNSUPPORTED", Assert.Throws<BusinessRuleException>(() =>
            AllocationOrder.Parse("""{"order":"LARGEST_FIRST","components":["PRINCIPAL"],"allowPrepayment":false}""")).Code);
        Assert.Equal("COL_ALLOCATION_ORDER_UNSUPPORTED", Assert.Throws<BusinessRuleException>(() =>
            AllocationOrder.Parse("""{"order":"DUE_DATE_THEN_SEQ","components":["MAINTENANCE_FEE"],"allowPrepayment":false}""")).Code);
        Assert.Equal("COL_ALLOCATION_ORDER_UNSUPPORTED", Assert.Throws<BusinessRuleException>(() =>
            AllocationOrder.Parse("""{"order":"DUE_DATE_THEN_SEQ","components":[],"allowPrepayment":false}""")).Code);
        Assert.False(AllocationOrder.Parse("""{"order":"DUE_DATE_THEN_SEQ","components":["PRINCIPAL"]}""").AllowPrepayment);
    }

    [Fact]
    public void Oldest_due_first_then_seq_each_filled_before_the_next()
    {
        var open = new[]
        {
            I(3, 3, "DUE", 0, 100), I(1, 1, "OVERDUE", -30, 50), I(2, 2, "PARTIALLY_PAID", -30, 70), I(4, 4, "NOT_DUE", 30, 500),
        };
        var plan = AllocationPlanner.Plan(200, open, Principal, Today);
        Assert.Equal([(1L, 50m), (2L, 70m), (3L, 80m)], plan);
    }

    [Fact]
    public void Money_left_over_stays_unallocated_unless_prepayment_is_allowed()
    {
        var open = new[] { I(1, 1, "DUE", 0, 100), I(2, 2, "NOT_DUE", 30, 500) };
        Assert.Equal(100m, AllocationPlanner.Plan(300, open, Principal, Today).Sum(x => x.Amount));
        var prepay = Principal with { AllowPrepayment = true };
        Assert.Equal([(1L, 100m), (2L, 200m)], AllocationPlanner.Plan(300, open, prepay, Today));
    }

    [Fact]
    public void Components_outside_the_rule_and_undated_installments_never_take_money()
    {
        var open = new[]
        {
            I(1, 1, "OVERDUE", -10, 100, "MAINTENANCE_FEE"), I(2, 2, "DUE", 0, 100, "LATE_INTEREST"),
            new OpenInstallment(3, 3, "PRINCIPAL", null, "NOT_DUE", 100), I(4, 4, "DUE", 0, 40),
        };
        var prepay = Principal with { AllowPrepayment = true };
        Assert.Equal([(4L, 40m)], AllocationPlanner.Plan(1_000, open, prepay, Today));
    }

    [Fact]
    public void A_not_due_status_whose_date_has_come_counts_as_due()
    {
        var open = new[] { I(1, 1, "NOT_DUE", 0, 100), I(2, 2, "NOT_DUE", 1, 100) };
        Assert.Equal([(1L, 100m)], AllocationPlanner.Plan(150, open, Principal, Today));
        Assert.Empty(AllocationPlanner.Plan(0, open, Principal, Today));
    }
}
