using LandBase.Modules.Accounting.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;

namespace LandBase.Modules.Collection;

/// <summary>Confirmed receipt vouchers for automatic journal drafts (ADR-041). Variant = receipt channel (cash, bank transfer …).</summary>
internal sealed class ReceiptPostingSource(IDbSession db) : RepositoryBase(db), IPostingSource
{
    public string SourceType => PostingSourceTypes.Receipt;

    public async Task<IReadOnlyList<PostingCandidate>> ListAsync(long legalEntityId, DateOnly from, DateOnly to, CancellationToken ct = default) =>
        (await QueryAsync<(long Id, string ReceiptNo, string ReceiptChannel, DateOnly ReceivedDate, decimal Amount, long? ProjectId)>("""
            SELECT Id, ReceiptNo, ReceiptChannel, ReceivedDate, Amount, ProjectId FROM pay.ReceiptVoucher
            WHERE LegalEntityId = @legalEntityId AND Status = 'CONFIRMED' AND IsDeleted = 0 AND ReceivedDate BETWEEN @from AND @to;
            """, new { legalEntityId, from, to }))
        .Select(r => new PostingCandidate(SourceType, r.Id, r.ReceiptNo, r.ReceiptChannel, r.ReceivedDate, r.Amount, r.ProjectId, $"Thu tiền theo phiếu {r.ReceiptNo}"))
        .ToList();
}

/// <summary><see cref="Contracts.IReceiptLedger"/>: confirmed receipts for cash books and bank statement matching (ADR-097).</summary>
internal sealed class ReceiptLedger(IDbSession db) : RepositoryBase(db), Contracts.IReceiptLedger
{
    private const string Select = """
        SELECT Id, ReceiptNo, LegalEntityId, ProjectId, TransactionId, ReceiptChannel, ReceivedDate, Amount, BankReference, CashAccountId
        FROM pay.ReceiptVoucher
        """;

    public async Task<IReadOnlyList<Contracts.ReceiptLedgerItem>> ConfirmedAsync(long legalEntityId, DateOnly? from, DateOnly to, CancellationToken ct = default) =>
        (await QueryAsync<Contracts.ReceiptLedgerItem>(Select + """
             WHERE LegalEntityId = @legalEntityId AND Status = 'CONFIRMED' AND IsDeleted = 0 AND (@from IS NULL OR ReceivedDate >= @from) AND ReceivedDate <= @to
             ORDER BY ReceivedDate, Id;
            """, new { legalEntityId, from, to })).ToList();

    public async Task<IReadOnlyList<Contracts.ReceiptLedgerItem>> ByIdsAsync(IReadOnlyCollection<long> ids, CancellationToken ct = default) =>
        ids.Count == 0 ? [] : (await QueryAsync<Contracts.ReceiptLedgerItem>(Select + " WHERE Id IN @ids AND Status = 'CONFIRMED' AND IsDeleted = 0;",
            new { ids = ids.ToArray() })).ToList();

    public async Task<decimal> ConfirmedTotalForTransactionAsync(long transactionId, CancellationToken ct = default) =>
        await ScalarAsync<decimal>("""
            SELECT ISNULL(SUM(Amount), 0) FROM pay.ReceiptVoucher WHERE TransactionId = @transactionId AND Status = 'CONFIRMED' AND IsDeleted = 0;
            """, new { transactionId });
}
