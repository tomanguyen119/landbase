using LandBase.Modules.Property.Contracts;
using LandBase.Modules.Sales.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Modules.Sales;

/// <summary>Read side of transactions for other modules (M12).</summary>
public sealed class SalesTransactionDirectory(IDbSession db) : RepositoryBase(db), ISalesTransactionDirectory
{
    public async Task<IReadOnlyList<long>> CustomerTransactionIdsAsync(long customerId, CancellationToken ct = default) =>
        (await QueryAsync<long>("""
            SELECT DISTINCT t.Id FROM sal.[Transaction] t JOIN sal.TransactionParty x ON x.TransactionId = t.Id
            WHERE x.CustomerId = @customerId AND x.ValidTo IS NULL AND t.IsDeleted = 0;
            """, new { customerId })).ToList();

    public Task<SalesTransactionInfo?> GetAsync(long transactionId, CancellationToken ct = default) =>
        FirstAsync<SalesTransactionInfo>("""
            SELECT Id, TransactionNo, LegalEntityId, ProjectId, PropertyId, PrimaryCustomerId, SalesUserId, Status, IsActive
            FROM sal.[Transaction] WHERE Id = @transactionId AND IsDeleted = 0;
            """, new { transactionId });

    public Task<SalesTransactionInfo?> ActiveForPropertyAsync(long propertyId, CancellationToken ct = default) =>
        FirstAsync<SalesTransactionInfo>("""
            SELECT TOP (1) Id, TransactionNo, LegalEntityId, ProjectId, PropertyId, PrimaryCustomerId, SalesUserId, Status, IsActive
            FROM sal.[Transaction] WHERE PropertyId = @propertyId AND IsActive = 1 AND IsDeleted = 0;
            """, new { propertyId });

    public async Task<IReadOnlyDictionary<long, string>> NumbersAsync(IReadOnlyCollection<long> transactionIds, CancellationToken ct = default)
    {
        if (transactionIds.Count == 0) return new Dictionary<long, string>();
        return (await QueryAsync<(long Id, string No)>("SELECT Id, TransactionNo AS No FROM sal.[Transaction] WHERE Id IN @ids;",
            new { ids = transactionIds.Distinct().ToArray() })).ToDictionary(x => x.Id, x => x.No);
    }
}

/// <summary>
/// Deposit collected by M12 (ADR-019): the amount is recomputed from the deposit installments by sal.usp_SyncDepositPaid (the column is
/// denied to the application); a deposit that becomes PAID moves its transaction and property BOOKED → DEPOSITED in the same database
/// transaction, unless the sales gate no longer allows DEPOSIT – then money is still recorded, the transaction stays BOOKED and the reason is
/// kept in the audit (BQ-104).
/// </summary>
public sealed class DepositCollection(IDbSession db, ICurrentUser me, TransactionService transactions, IPropertyStatusService statuses, IOutbox outbox,
    IAuditLog audit, IClock clock) : RepositoryBase(db), IDepositCollection
{
    public async Task<DepositCollectionResult> ApplyCollectedAsync(long depositId, CancellationToken ct = default)
    {
        if (Db.Transaction is null) throw new InvalidOperationException("Deposit collection runs inside a transaction.");
        var d = await FirstAsync<(long Id, string DepositNo, long LegalEntityId, long TransactionId, string Status, decimal PaidAmount)>("""
            SELECT Id, DepositNo, LegalEntityId, TransactionId, Status, PaidAmount FROM sal.Deposit WITH (UPDLOCK, ROWLOCK) WHERE Id = @depositId AND IsDeleted = 0;
            """, new { depositId });
        if (d == default) throw new NotFoundException("Đặt cọc", depositId);
        var after = await FirstAsync<(string Status, decimal PaidAmount, decimal Amount)>(
            "EXEC sal.usp_SyncDepositPaid @DepositId = @depositId, @UserId = @UserId;", new { depositId, me.UserId });
        var t = await FirstAsync<(long Id, string TransactionNo, long ProjectId, long PropertyId, string Status)>("""
            SELECT Id, TransactionNo, ProjectId, PropertyId, Status FROM sal.[Transaction] WITH (UPDLOCK, ROWLOCK) WHERE Id = @TransactionId;
            """, new { d.TransactionId });
        string? note = null;
        var txStatus = t.Status;
        if (d.Status == "PENDING_PAYMENT" && after.Status == "PAID")
        {
            var now = clock.UtcNow;
            await outbox.EnqueueAsync(new DepositPaid(me.TenantId, d.LegalEntityId, d.Id, d.DepositNo, t.Id, after.Amount, now), ct);
            if (t.Status == "BOOKED")
            {
                var cmd = new StatusChangeCommand(t.PropertyId, StatusDimensions.Sales, "DEPOSITED", "sal", TriggerKinds.Command, SourceType: "Deposit",
                    SourceId: d.Id, Reason: "Đã nộp đủ tiền cọc", TransactionId: t.Id);
                var preview = await statuses.PreviewAsync(cmd, ct);
                if (preview.Allowed)
                {
                    await transactions.MoveTransactionAsync(t.Id, "BOOKED", "DEPOSITED", "Đã nộp đủ tiền cọc", DepositService.Entity, d.Id, now);
                    await statuses.ChangeAsync(cmd, ct);
                    await outbox.EnqueueAsync(new TransactionStatusChanged(me.TenantId, d.LegalEntityId, t.Id, t.TransactionNo, t.ProjectId, t.PropertyId, "BOOKED",
                        "DEPOSITED", "Deposit", d.Id, now), ct);
                    txStatus = "DEPOSITED";
                }
                else note = $"{preview.ErrorCode}: {preview.Message}";
            }
        }
        if (after.PaidAmount != d.PaidAmount)
            await audit.WriteAsync("COLLECT", DepositService.Entity, d.Id, before: new { d.Status, d.PaidAmount },
                after: new { after.Status, after.PaidAmount, TransactionStatus = txStatus, note }, legalEntityId: d.LegalEntityId, ct: ct);
        return new DepositCollectionResult(d.Id, after.Status, after.PaidAmount, after.Amount, txStatus, note);
    }
}

/// <summary>
/// AGENCY-channel deals for the commission engine of M10 (ADR-076). Milestones are the first time the transaction reached the status in its history:
/// deposit paid = DEPOSITED, contract signed = CONTRACT_SIGNED, handover = HANDED_OVER. Prices are those of the accepted quotation.
/// </summary>
public sealed class AgencySalesFeed(IDbSession db) : RepositoryBase(db), IAgencySalesFeed
{
    public async Task<IReadOnlyList<AgencyDealFacts>> AgencyDealsAsync(long? partnerId, CancellationToken ct = default) =>
        (await QueryAsync<AgencyDealFacts>("""
            SELECT t.Id AS TransactionId, t.TransactionNo, t.LegalEntityId, t.ProjectId, t.SubdivisionId, t.PropertyId, t.AgencyPartnerId, t.Status, t.IsActive,
                   t.SwappedFromTransactionId, q.AcceptedAt AS PriceFixedAt, q.PriceExVat AS ListPriceExVat, q.DiscountTotal, q.NetPriceExVat,
                   q.LandValueDeductible, q.VatAmount, q.MaintenanceFee, q.TotalPrice,
                   (SELECT MIN(h.CreatedAt) FROM sal.TransactionStatusHistory h WHERE h.TransactionId = t.Id AND h.ToStatus = 'DEPOSITED') AS DepositPaidAt,
                   (SELECT MIN(h.CreatedAt) FROM sal.TransactionStatusHistory h WHERE h.TransactionId = t.Id AND h.ToStatus = 'CONTRACT_SIGNED') AS ContractSignedAt,
                   (SELECT MIN(h.CreatedAt) FROM sal.TransactionStatusHistory h WHERE h.TransactionId = t.Id AND h.ToStatus = 'HANDED_OVER') AS HandedOverAt,
                   CASE WHEN t.IsActive = 0 THEN t.StatusChangedAt END AS ClosedAt
            FROM sal.[Transaction] t
            OUTER APPLY (SELECT TOP (1) x.* FROM sal.Quotation x
                         WHERE x.TransactionId = t.Id AND x.IsDeleted = 0 AND x.AcceptedAt IS NOT NULL
                         ORDER BY CASE WHEN x.Id = t.AcceptedQuotationId THEN 0 ELSE 1 END, x.AcceptedAt DESC) q
            WHERE t.SalesChannel = 'AGENCY' AND t.IsDeleted = 0 AND (@partnerId IS NULL OR t.AgencyPartnerId = @partnerId) AND q.Id IS NOT NULL
            ORDER BY t.Id;
            """, new { partnerId })).ToList();
}

/// <summary>ADR-096: the deposited deal of a CRM opportunity (DEPOSITED or later, not cancelled / released / expired / terminated / swapped out).</summary>
public sealed class OpportunityDealCheck(IDbSession db) : RepositoryBase(db), LandBase.Modules.Crm.Contracts.IOpportunityDealCheck
{
    public Task<long?> DepositedDealAsync(long opportunityId, long? transactionId, CancellationToken ct = default) =>
        FirstAsync<long?>("""
            SELECT TOP (1) Id FROM sal.[Transaction]
            WHERE IsDeleted = 0 AND (OpportunityId = @opportunityId OR Id = @transactionId)
              AND Status IN ('DEPOSITED', 'CONTRACT_DRAFTING', 'CONTRACT_SIGNED', 'HANDED_OVER', 'CERTIFIED', 'COMPLETED')
            ORDER BY CASE WHEN Id = @transactionId THEN 0 ELSE 1 END, Id DESC;
            """, new { opportunityId, transactionId });

    public Task<long?> ActiveDealAsync(long opportunityId, long? transactionId, CancellationToken ct = default) =>
        FirstAsync<long?>("""
            SELECT TOP (1) Id FROM sal.[Transaction]
            WHERE IsDeleted = 0 AND IsActive = 1 AND (OpportunityId = @opportunityId OR Id = @transactionId)
            ORDER BY CASE WHEN Id = @transactionId THEN 0 ELSE 1 END, Id DESC;
            """, new { opportunityId, transactionId });
}
