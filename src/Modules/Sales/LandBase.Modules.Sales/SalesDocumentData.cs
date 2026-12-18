using LandBase.Modules.Sales.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;

namespace LandBase.Modules.Sales;

/// <summary>Applied policies / promotions of a quotation for generated documents (ADR-085); the values are the ones fixed when the quotation was priced.</summary>
internal sealed class SalesDocumentData(IDbSession db) : RepositoryBase(db), ISalesDocumentData
{
    public async Task<IReadOnlyList<SalesAppliedPolicy>> AppliedPoliciesAsync(long quotationId, CancellationToken ct = default) =>
        (await QueryAsync<SalesAppliedPolicy>("""
            SELECT PolicyCode, PolicyVersionNo, Description, Effect, Amount, BenefitKind, InstallmentSeqNo FROM sal.QuotationPolicyLine
            WHERE QuotationId = @quotationId AND Result = 'APPLIED' ORDER BY ApplyOrder, Id;
            """, new { quotationId })).ToList();
}
