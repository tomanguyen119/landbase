namespace LandBase.Modules.Agency.Contracts;

/// <summary>Permissions of M10 slice 1 (05 §7 agy.*; ADR-024).</summary>
public static class AgencyPermissions
{
    public const string PartnerView = "agy.partner.view";
    /// <summary>Register agency partners and keep their contact details.</summary>
    public const string PartnerManage = "agy.partner.manage";
    /// <summary>Activate, reinstate, suspend or terminate a partner – a person other than its author.</summary>
    public const string PartnerActivate = "agy.partner.activate";
    public const string ContractView = "agy.contract.view";
    /// <summary>Draft, submit and cancel distribution contracts; copy the commission terms of the signed contract.</summary>
    public const string ContractManage = "agy.contract.manage";
    /// <summary>Approve, return, suspend, resume, terminate a distribution contract – a person other than its author.</summary>
    public const string ContractApprove = "agy.contract.approve";
    /// <summary>Allocate units / subdivisions to a distribution contract and revoke allocations.</summary>
    public const string AllocationManage = "agy.allocation.manage";
}

/// <summary>Whether an agency may sell a unit today: partner and contract ACTIVE and in force, the unit allocated to the contract.</summary>
public sealed record AgencySaleCheck(bool Allowed, string? Code, string? Message, long? ContractId, int? MaxActiveHolds);

/// <summary>Read side of M10 for other modules (no permission check: the caller checks its own permission).</summary>
public interface IAgencyDirectory
{
    Task<AgencySaleCheck> CheckSaleAsync(long partnerId, long propertyId, DateOnly onDate, CancellationToken ct = default);
    Task<IReadOnlyDictionary<long, string>> NamesAsync(IReadOnlyCollection<long> partnerIds, CancellationToken ct = default);

    /// <summary>Partner codes by id – the agency.partnerCode fact of sales promotions (ADR-083).</summary>
    Task<IReadOnlyDictionary<long, string>> CodesAsync(IReadOnlyCollection<long> partnerIds, CancellationToken ct = default);

    /// <summary>Status of the partner (DRAFT, ACTIVE, SUSPENDED, TERMINATED) or null when unknown.</summary>
    Task<string?> PartnerStatusAsync(long partnerId, CancellationToken ct = default);
}
