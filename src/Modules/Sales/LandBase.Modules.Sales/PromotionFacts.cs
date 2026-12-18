using LandBase.Modules.Agency.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Modules.Sales;

/// <summary>
/// The sales facts of promotions (ADR-083) that only M09 knows, read from its own tables – never typed in by the sales person:
///  • customer.isExistingBuyer – the customer is a buyer / co-buyer (current party) of another transaction whose contract was signed
///    (CONTRACT_SIGNED, HANDED_OVER, CERTIFIED, COMPLETED), in any project of the tenant;
///  • deal.unitCount – active transactions of the customer (primary buyer) in the project, plus the units being quoted / simulated that are not
///    transactions yet ("mua sỉ ≥ N căn");
///  • date.hold – business date of the first hold of the transaction (early booking);
///  • date.deposit – business date the full deposit was paid (first move to DEPOSITED, ADR-095 BQ-176). Before that the fact is today's business
///    date and "date.deposit#provisional" is true, so a line that depends on it is shown as a conditional (provisional) offer;
///  • agency.partnerCode – code of the agency partner of an AGENCY transaction.
/// customer.isEmployee is not derived (no link between customers and HR employees yet – BQ in ADR-083): use customer.segment instead.
/// </summary>
public sealed class PromotionFacts(IDbSession db, IAgencyDirectory agencies, IClock clock) : RepositoryBase(db)
{
    public static readonly string[] SignedStatuses = ["CONTRACT_SIGNED", "HANDED_OVER", "CERTIFIED", "COMPLETED"];

    public async Task AddAsync(IDictionary<string, object?> facts, long projectId, long? customerId, long? transactionId, long? agencyPartnerId,
        int extraUnits, CancellationToken ct)
    {
        if (agencyPartnerId is { } partner)
            facts["agency.partnerCode"] = (await agencies.CodesAsync([partner], ct)).GetValueOrDefault(partner);
        if (customerId is { } cid)
        {
            facts["customer.isExistingBuyer"] = await ScalarAsync<int>("""
                SELECT CASE WHEN EXISTS (
                    SELECT 1 FROM sal.TransactionParty x JOIN sal.[Transaction] t ON t.Id = x.TransactionId
                    WHERE x.CustomerId = @cid AND x.ValidTo IS NULL AND x.PartyRole IN ('BUYER','CO_BUYER') AND t.IsDeleted = 0
                      AND t.Status IN @SignedStatuses AND (@transactionId IS NULL OR t.Id <> @transactionId)) THEN 1 ELSE 0 END;
                """, new { cid, transactionId, SignedStatuses }) == 1;
            var active = await ScalarAsync<int>("""
                SELECT COUNT(*) FROM sal.[Transaction]
                WHERE PrimaryCustomerId = @cid AND ProjectId = @projectId AND IsActive = 1 AND IsDeleted = 0;
                """, new { cid, projectId });
            facts["deal.unitCount"] = (decimal)(active + extraUnits);
        }
        else if (extraUnits > 0) facts["deal.unitCount"] = (decimal)extraUnits;
        if (transactionId is { } tx)
        {
            var heldAt = await FirstAsync<DateTime?>("SELECT MIN(HeldAt) FROM sal.Hold WHERE TransactionId = @tx AND IsDeleted = 0;", new { tx });
            if (heldAt is { } h) facts["date.hold"] = clock.ToBusinessDate(h);
            var depositedAt = await FirstAsync<DateTime?>(
                "SELECT MIN(CreatedAt) FROM sal.TransactionStatusHistory WHERE TransactionId = @tx AND ToStatus = 'DEPOSITED';", new { tx });
            if (depositedAt is { } d) facts["date.deposit"] = clock.ToBusinessDate(d);
        }
        if (!facts.ContainsKey("date.deposit"))
        {
            facts["date.deposit"] = clock.BusinessToday;
            facts["date.deposit#provisional"] = true;
        }
    }
}
