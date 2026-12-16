using LandBase.Platform.Abstractions;
using LandBase.Platform.Rules;
using LandBase.SharedKernel;

namespace LandBase.UnitTests;

public sealed class RuleResolverTests
{
    private static readonly DateOnly D = new(2027, 3, 1);

    private static RuleVersionRow V(long id, long? le = null, long? project = null, long? type = null, string? kind = null,
        DateOnly? from = null, DateOnly? to = null, string status = RuleStatus.Approved) =>
        new(id, 1, "R", le, project, type, kind, $"{{\"id\":{id}}}", null, 1, from ?? new DateOnly(2027, 1, 1), to, status);

    [Fact]
    public void No_applicable_version_returns_null_never_a_default() =>
        Assert.Null(RuleResolver.Pick([V(1, le: 9)], new RuleScope(LegalEntityId: 1), D));

    [Fact]
    public void Only_approved_versions_apply()
    {
        foreach (var s in new[] { RuleStatus.Draft, RuleStatus.PendingApproval, RuleStatus.Rejected, RuleStatus.Retired })
            Assert.Null(RuleResolver.Pick([V(1, status: s)], new RuleScope(), D));
    }

    [Theory]
    [InlineData("2026-12-31", false)]
    [InlineData("2027-01-01", true)]
    [InlineData("2027-06-30", true)]
    [InlineData("2027-07-01", false)]
    public void Effective_range_is_inclusive(string date, bool applies) =>
        Assert.Equal(applies, RuleResolver.Applies(V(1, to: new DateOnly(2027, 6, 30)), new RuleScope(), DateOnly.Parse(date)));

    [Fact]
    public void The_most_specific_version_wins()
    {
        var rows = new[] { V(1), V(2, le: 5), V(3, le: 5, kind: "SALE"), V(4, type: 7), V(5, project: 3) };
        Assert.Equal(1, RuleResolver.Pick(rows, new RuleScope(6), D)!.VersionId);
        Assert.Equal(2, RuleResolver.Pick(rows, new RuleScope(5), D)!.VersionId);
        Assert.Equal(3, RuleResolver.Pick(rows, new RuleScope(5, TransactionKind: "SALE"), D)!.VersionId);
        Assert.Equal(4, RuleResolver.Pick(rows, new RuleScope(5, PropertyTypeId: 7, TransactionKind: "SALE"), D)!.VersionId);
        Assert.Equal(5, RuleResolver.Pick(rows, new RuleScope(5, 3, 7, "SALE"), D)!.VersionId);
    }

    [Fact]
    public void Every_scope_shape_has_a_distinct_specificity()
    {
        var scores = new HashSet<int>();
        foreach (var le in new long?[] { null, 1 })
        foreach (var p in new long?[] { null, 1 })
        foreach (var t in new long?[] { null, 1 })
        foreach (var k in new[] { null, "K" })
            Assert.True(scores.Add(RuleResolver.Specificity(V(0, le, p, t, k))));
        Assert.Equal(16, scores.Count);
    }

    [Fact]
    public void Two_overlapping_versions_of_the_same_scope_are_an_error_not_a_guess() =>
        Assert.Throws<InvalidOperationException>(() => RuleResolver.Pick([V(1, le: 5), V(2, le: 5)], new RuleScope(5), D));

    [Theory]
    [InlineData("2027-01-01", null, "2027-06-01", null, true)]
    [InlineData("2027-01-01", "2027-05-31", "2027-06-01", null, false)]
    [InlineData("2027-06-01", null, "2027-01-01", "2027-06-01", true)]
    public void Overlap_detection(string fa, string? ta, string fb, string? tb, bool expected) =>
        Assert.Equal(expected, RuleResolver.Overlaps(DateOnly.Parse(fa), ta is null ? null : DateOnly.Parse(ta),
            DateOnly.Parse(fb), tb is null ? null : DateOnly.Parse(tb)));

    [Fact]
    public void Scope_dimensions_must_be_allowed_by_the_definition()
    {
        RuleAdministration.EnsureScopeAllowed("LEGAL_ENTITY", new RuleScope(1));
        Assert.Equal("RULE_SCOPE_NOT_ALLOWED",
            Assert.Throws<BusinessRuleException>(() => RuleAdministration.EnsureScopeAllowed("LEGAL_ENTITY", new RuleScope(1, ProjectId: 2))).Code);
        Assert.Throws<BusinessRuleException>(() => RuleAdministration.EnsureScopeAllowed("", new RuleScope(TransactionKind: "X")));
    }
}
