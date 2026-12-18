using LandBase.Platform.Abstractions;

namespace LandBase.Modules.Construction.Contracts;

/// <summary>Permissions of M14 slice 1 (05 §7 ops.*; ADR-034).</summary>
public static class ConstructionPermissions
{
    public const string MilestoneView = "ops.milestone.view";
    /// <summary>Plan milestones of a project / subdivision (code, name, planned date), cancel a planned one.</summary>
    public const string MilestoneManage = "ops.milestone.manage";
    /// <summary>Report a milestone reached, with the acceptance record (site / supervision).</summary>
    public const string MilestoneReport = "ops.milestone.report";
    /// <summary>Confirm a reported milestone (another person; dates MILESTONE installments) or send it back.</summary>
    public const string MilestoneConfirm = "ops.milestone.confirm";
}

/// <summary>Outbox event: a construction milestone was confirmed (03 Milestone.Confirmed; ids and dates only).</summary>
public sealed record MilestoneConfirmed(long TenantId, long? LegalEntityId, long MilestoneId, long ProjectId, long? SubdivisionId, string MilestoneCode,
    DateOnly ReachedDate, DateOnly DueDate, int InstallmentsDated, DateTime ConfirmedAt) : IIntegrationEvent
{
    public string EventType => "Milestone.Confirmed";
    public int EventVersion => 1;
}

/// <summary>Read side of construction milestones for other modules (ADR-089: the due term of a MILESTONE installment names the milestone).
/// No permission check: the caller checks its own.</summary>
public interface IMilestoneDirectory
{
    /// <summary>Milestone names of a project by code (any subdivision; cancelled ones left out). Codes without a planned milestone are absent.</summary>
    Task<IReadOnlyDictionary<string, string>> NamesAsync(long projectId, IReadOnlyCollection<string> codes, CancellationToken ct = default);
}
