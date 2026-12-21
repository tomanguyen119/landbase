using LandBase.Modules.Collection.Contracts;
using LandBase.Modules.Contract.Contracts;
using LandBase.Modules.Project.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Modules.Contract;

/// <param name="ByStatus">Count per contract status (every status, cancelled included).</param>
/// <param name="ValueIncVat">Contract value incl. VAT of the contracts that are not cancelled / terminated.</param>
/// <param name="Settled">Signed contracts whose current payment schedule has no outstanding amount (see <see cref="ContractProgress.Settled"/>).</param>
/// <param name="CreatedLast30">Contracts created in the 30 days up to today; <paramref name="CreatedPrev30"/> the 30 days before.</param>
public sealed record ContractSummaryDto(int Total, IReadOnlyDictionary<string, int> ByStatus, decimal ValueIncVat, decimal SignedValueIncVat, int Settled,
    decimal SettledValueIncVat, int CreatedLast30, int CreatedPrev30, DateOnly AsOf);

/// <summary>
/// Payment progress of a contract from M12 (ADR-127): the current schedule of its deal – due, paid (allocated), waived and outstanding, all
/// components. Settled = SIGNED and the schedule has live installments and nothing outstanding. Cash collected, never accounting revenue.
/// </summary>
public sealed record ContractProgress(long ContractId, long TransactionId, decimal ContractValueIncVat, bool HasSchedule, decimal Due, decimal Paid,
    decimal Waived, decimal Outstanding, bool Settled);

/// <summary>
/// Overview of the sale contracts the user may see (contract list page, ADR-127): counts and values by status and the payment progress read from
/// M12 through <see cref="ICollectionQuery"/> – no cross-schema SQL. Same permission and project scope as the contract list.
/// </summary>
public sealed class ContractOverviewService(IDbSession db, IPermissionChecker permissions, IProjectAccess access, ICollectionQuery collection, IClock clock)
    : RepositoryBase(db)
{
    private static readonly string[] Closed = ["CANCELLED", "TERMINATED"];

    private sealed record Item(long Id, long TransactionId, string Status, decimal ContractValueIncVat, DateTime CreatedAt);

    private async Task<List<Item>> ItemsAsync(long? projectId, IReadOnlyCollection<long>? ids, string? status, CancellationToken ct)
    {
        permissions.Ensure(ContractPermissions.ContractView);
        var scope = await access.ForPermissionAsync(ContractPermissions.ContractView, ct);
        return (await QueryAsync<Item>("""
            SELECT Id, TransactionId, Status, ContractValueIncVat, CreatedAt FROM ctr.Contract
            WHERE IsDeleted = 0 AND (@all = 1 OR ProjectId IN @projectIds) AND (@projectId IS NULL OR ProjectId = @projectId)
              AND (@noIds = 1 OR Id IN @ids) AND (@status IS NULL OR Status = @status);
            """, new
            {
                all = scope.All, projectIds = scope.ProjectIds.DefaultIfEmpty(-1).ToArray(), projectId, status,
                noIds = ids is null, ids = (ids ?? []).DefaultIfEmpty(-1).ToArray(),
            })).ToList();
    }

    private async Task<List<ContractProgress>> ProgressOfAsync(List<Item> items, CancellationToken ct)
    {
        var money = (await collection.CurrentScheduleMoneyAsync(items.Select(x => x.TransactionId).ToList(), ct)).ToDictionary(x => x.TransactionId);
        return items.Select(x =>
        {
            var m = money.GetValueOrDefault(x.TransactionId);
            var has = m is not null && m.Installments > 0;
            return new ContractProgress(x.Id, x.TransactionId, x.ContractValueIncVat, has, m?.Due ?? 0, m?.Paid ?? 0, m?.Waived ?? 0, m?.Outstanding ?? 0,
                x.Status == "SIGNED" && has && m!.Outstanding <= 0);
        }).ToList();
    }

    public async Task<ContractSummaryDto> SummaryAsync(long? projectId, CancellationToken ct = default)
    {
        var items = await ItemsAsync(projectId, null, null, ct);
        var today = clock.BusinessToday;
        var since = today.AddDays(-29).ToDateTime(TimeOnly.MinValue).AddHours(-7); // business days in UTC+7
        var prevSince = since.AddDays(-30);
        var signed = items.Where(x => x.Status == "SIGNED").ToList();
        var settled = (await ProgressOfAsync(signed, ct)).Where(x => x.Settled).ToList();
        return new ContractSummaryDto(items.Count, items.GroupBy(x => x.Status).ToDictionary(g => g.Key, g => g.Count()),
            items.Where(x => !Closed.Contains(x.Status)).Sum(x => x.ContractValueIncVat), signed.Sum(x => x.ContractValueIncVat), settled.Count,
            settled.Sum(x => x.ContractValueIncVat), items.Count(x => x.CreatedAt >= since), items.Count(x => x.CreatedAt >= prevSince && x.CreatedAt < since),
            today);
    }

    /// <summary>Progress of the given contracts (at most 200, those outside the user's scope are left out).</summary>
    public async Task<IReadOnlyList<ContractProgress>> ProgressAsync(IReadOnlyCollection<long> ids, CancellationToken ct = default)
    {
        if (ids.Count > 200) throw ValidationException.For("ids", "Tối đa 200 hợp đồng mỗi lần.");
        if (ids.Count == 0) return [];
        return await ProgressOfAsync(await ItemsAsync(null, ids, null, ct), ct);
    }

    /// <summary>Ids of the settled contracts in scope (the "Đã tất toán" filter of the list).</summary>
    public async Task<IReadOnlyList<long>> SettledIdsAsync(long? projectId, CancellationToken ct = default) =>
        (await ProgressOfAsync(await ItemsAsync(projectId, null, "SIGNED", ct), ct)).Where(x => x.Settled).Select(x => x.ContractId).ToList();
}
