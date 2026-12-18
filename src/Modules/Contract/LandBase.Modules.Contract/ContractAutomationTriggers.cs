using LandBase.Modules.Sales.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;

namespace LandBase.Modules.Contract;

/// <summary>Contract trigger for automation rules (ADR-081): a sale contract was signed and verified. Owner = salesperson, customer = buyer.</summary>
internal sealed class ContractAutomationTriggers(IDbSession db, ISalesTransactionDirectory deals) : RepositoryBase(db), IAutomationTriggerSource
{
    public IReadOnlyList<AutomationTrigger> Triggers { get; } =
    [
        new("CONTRACT_SIGNED", "Hợp đồng mua bán đã ký", "CONTRACT", AutomationTrigger.KindEvent, "Contract.Signed", "ctr.Contract",
        [
            new("contract_no", "Số hợp đồng", AutomationFieldTypes.String),
            new("contract_kind", "Loại hợp đồng", AutomationFieldTypes.Enum, ["SALE_APARTMENT", "SALE_HOUSE", "LAND_USE_TRANSFER", "DEPOSIT_AGREEMENT", "APPENDIX", "LIQUIDATION"]),
            new("contract_status", "Trạng thái hợp đồng", AutomationFieldTypes.Enum,
                ["DRAFT", "CHECKING", "LEGAL_REVIEW", "PENDING_APPROVAL", "APPROVED", "SENT_FOR_SIGNING", "SIGNED", "LIQUIDATED", "TERMINATED", "CANCELLED"]),
            new("contract_value", "Giá trị hợp đồng (gồm VAT)", AutomationFieldTypes.Number),
            new("signed_date", "Ngày ký", AutomationFieldTypes.Date),
            new("project_id", "Dự án", AutomationFieldTypes.Id),
            new("property_id", "Sản phẩm", AutomationFieldTypes.Id),
            new("sales_user_id", "Nhân viên kinh doanh", AutomationFieldTypes.Id),
        ], HasCustomer: true, HasOwner: true, CanCreateTask: true),
    ];

    private sealed record Row(long Id, string ContractNo, string ContractKind, string Status, long LegalEntityId, long TransactionId, long ProjectId,
        long PropertyId, long SalesUserId, decimal ContractValueIncVat, DateTime? SignedDate);

    private async Task<AutomationFact?> LoadAsync(string trigger, string key, long contractId, DateTime at, CancellationToken ct)
    {
        var c = await FirstAsync<Row>("""
            SELECT Id, ContractNo, ContractKind, Status, LegalEntityId, TransactionId, ProjectId, PropertyId, SalesUserId, ContractValueIncVat,
                   CAST(SignedDate AS datetime2) AS SignedDate
            FROM ctr.Contract WHERE Id = @contractId AND IsDeleted = 0;
            """, new { contractId });
        if (c is null) return null;
        var deal = await deals.GetAsync(c.TransactionId, ct);
        var fields = new Dictionary<string, object?>
        {
            ["contract_no"] = c.ContractNo, ["contract_kind"] = c.ContractKind, ["contract_status"] = c.Status, ["contract_value"] = c.ContractValueIncVat,
            ["signed_date"] = c.SignedDate is { } d ? DateOnly.FromDateTime(d) : null, ["project_id"] = c.ProjectId, ["property_id"] = c.PropertyId,
            ["sales_user_id"] = c.SalesUserId,
        };
        return new AutomationFact(trigger, key, "ctr.Contract", c.Id, c.LegalEntityId, c.ProjectId, deal?.PrimaryCustomerId, c.SalesUserId, null, fields, at);
    }

    public Task<AutomationFact?> FromEventAsync(string triggerCode, OutboxEnvelope e, CancellationToken ct = default) =>
        AutomationPayload.Root(e).Long("contractId") is { } id ? LoadAsync(triggerCode, $"evt:{e.EventId:N}", id, e.OccurredAt, ct) : Task.FromResult<AutomationFact?>(null);

    public Task<IReadOnlyList<AutomationFact>> ScanAsync(string triggerCode, int offset, DateTime utcNow, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<AutomationFact>>([]);

    public Task<AutomationFact?> ReloadAsync(AutomationFact original, CancellationToken ct = default) =>
        LoadAsync(original.TriggerCode, original.EventKey, original.EntityId, original.OccurredAt, ct);
}
