using LandBase.Modules.Property.Contracts;
using LandBase.Modules.Sales.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Modules.Sales;

/// <summary>M09 side of a sale contract (ADR-020). No permission check here: M11 checks its own permission and the project scope.</summary>
public sealed class SalesContracting(IDbSession db, ICurrentUser me, TransactionService transactions, IOutbox outbox,
    IAuditLog audit, IClock clock) : RepositoryBase(db), ISalesContracting
{
    public const string SourceType = "Contract";

    public async Task<SalesDealInfo?> GetDealAsync(long transactionId, CancellationToken ct = default)
    {
        var t = await FirstAsync<TxRow>("""
            SELECT Id, TransactionNo, LegalEntityId, ProjectId, SubdivisionId, PropertyId, PrimaryCustomerId, SalesUserId, Status, IsActive, ContractId,
                   AcceptedQuotationId
            FROM sal.[Transaction] WHERE Id = @transactionId AND IsDeleted = 0;
            """, new { transactionId });
        if (t is null) return null;
        var q = await FirstAsync<SalesQuotationInfo>("""
            SELECT Id, QuotationNo, PaymentPlanTemplateId, PriceExVat, DiscountTotal, NetPriceExVat, LandValueDeductible, VatAmount, MaintenanceFee,
                   TotalPrice, ExpectedSignDate, AcceptedAt
            FROM sal.Quotation WHERE TransactionId = @transactionId AND Status = 'ACCEPTED' AND IsDeleted = 0;
            """, new { transactionId });
        var parties = (await QueryAsync<SalesPartyInfo>("""
            SELECT CustomerId, PartyRole, OwnershipPct FROM sal.TransactionParty WHERE TransactionId = @transactionId AND ValidTo IS NULL ORDER BY Id;
            """, new { transactionId })).ToList();
        var deposits = (await QueryAsync<SalesDepositInfo>("""
            SELECT Id, DepositNo, Amount, PaidAmount, Status FROM sal.Deposit WHERE TransactionId = @transactionId AND IsDeleted = 0 ORDER BY Id;
            """, new { transactionId })).ToList();
        return new SalesDealInfo(t.Id, t.TransactionNo, t.LegalEntityId, t.ProjectId, t.SubdivisionId, t.PropertyId, t.PrimaryCustomerId, t.SalesUserId,
            t.Status, t.IsActive, t.ContractId, q, parties, deposits);
    }

    public async Task StartDraftingAsync(long transactionId, long contractId, string contractNo, CancellationToken ct = default)
    {
        var t = await LockAsync(transactionId);
        var now = clock.UtcNow;
        await transactions.MoveTransactionAsync(t.Id, "DEPOSITED", "CONTRACT_DRAFTING", $"Soạn hợp đồng {contractNo}", SourceType, contractId, now);
        await outbox.EnqueueAsync(new TransactionStatusChanged(me.TenantId, t.LegalEntityId, t.Id, t.TransactionNo, t.ProjectId, t.PropertyId, "DEPOSITED",
            "CONTRACT_DRAFTING", SourceType, contractId, now), ct);
    }

    public async Task StopDraftingAsync(long transactionId, long contractId, string reason, CancellationToken ct = default)
    {
        var t = await LockAsync(transactionId);
        var now = clock.UtcNow;
        await transactions.MoveTransactionAsync(t.Id, "CONTRACT_DRAFTING", "DEPOSITED", reason, SourceType, contractId, now);
        await outbox.EnqueueAsync(new TransactionStatusChanged(me.TenantId, t.LegalEntityId, t.Id, t.TransactionNo, t.ProjectId, t.PropertyId,
            "CONTRACT_DRAFTING", "DEPOSITED", SourceType, contractId, now), ct);
    }

    public async Task MarkSignedAsync(long transactionId, long contractId, string contractNo, CancellationToken ct = default)
    {
        if (Db.Transaction is null) throw new InvalidOperationException("Marking a contract signed runs inside a transaction.");
        var t = await LockAsync(transactionId);
        var now = clock.UtcNow;
        var reason = $"Ký hợp đồng {contractNo}";
        await transactions.MoveTransactionAsync(t.Id, "CONTRACT_DRAFTING", "CONTRACT_SIGNED", reason, SourceType, contractId, now);
        await ExecAsync("UPDATE sal.[Transaction] SET ContractId = @contractId WHERE Id = @Id;", new { contractId, t.Id });
        var applied = await ExecAsync("""
            UPDATE sal.Deposit SET Status = 'APPLIED', UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
            WHERE TransactionId = @Id AND Status = 'PAID' AND IsDeleted = 0;
            """, new { t.Id, me.UserId });
        await transactions.ChangePropertyAsync(t.PropertyId, "CONTRACT_SIGNED", t.Id, SourceType, contractId, reason, ct);
        await outbox.EnqueueAsync(new TransactionStatusChanged(me.TenantId, t.LegalEntityId, t.Id, t.TransactionNo, t.ProjectId, t.PropertyId,
            "CONTRACT_DRAFTING", "CONTRACT_SIGNED", SourceType, contractId, now), ct);
        await audit.WriteAsync("CONTRACT_SIGNED", TransactionService.Entity, t.Id, before: new { t.Status },
            after: new { Status = "CONTRACT_SIGNED", ContractId = contractId, DepositsApplied = applied }, legalEntityId: t.LegalEntityId, ct: ct);
    }

    public async Task MarkHandedOverAsync(long transactionId, long handoverItemId, DateTime handedOverAt, CancellationToken ct = default)
    {
        if (Db.Transaction is null) throw new InvalidOperationException("Marking a deal handed over runs inside a transaction.");
        var t = await LockAsync(transactionId);
        await transactions.MoveTransactionAsync(t.Id, "CONTRACT_SIGNED", "HANDED_OVER", "Hoàn tất bàn giao", "HandoverItem", handoverItemId, handedOverAt);
        await outbox.EnqueueAsync(new TransactionStatusChanged(me.TenantId, t.LegalEntityId, t.Id, t.TransactionNo, t.ProjectId, t.PropertyId,
            "CONTRACT_SIGNED", "HANDED_OVER", "HandoverItem", handoverItemId, handedOverAt), ct);
        await audit.WriteAsync("HANDED_OVER", TransactionService.Entity, t.Id, before: new { t.Status }, after: new { Status = "HANDED_OVER", handoverItemId },
            legalEntityId: t.LegalEntityId, ct: ct);
    }

    private async Task<TxRow> LockAsync(long transactionId) =>
        await FirstAsync<TxRow>("""
            SELECT Id, TransactionNo, LegalEntityId, ProjectId, SubdivisionId, PropertyId, PrimaryCustomerId, SalesUserId, Status, IsActive, ContractId,
                   AcceptedQuotationId
            FROM sal.[Transaction] WITH (UPDLOCK, ROWLOCK) WHERE Id = @transactionId AND IsDeleted = 0;
            """, new { transactionId }) ?? throw new NotFoundException("Giao dịch", transactionId);

    private sealed record TxRow(long Id, string TransactionNo, long LegalEntityId, long ProjectId, long SubdivisionId, long PropertyId, long PrimaryCustomerId,
        long SalesUserId, string Status, bool IsActive, long? ContractId, long? AcceptedQuotationId);
}
