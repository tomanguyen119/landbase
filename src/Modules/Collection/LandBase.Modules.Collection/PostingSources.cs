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
