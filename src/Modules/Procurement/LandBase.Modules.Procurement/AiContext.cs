using LandBase.Platform.AI.Abstractions;

namespace LandBase.Modules.Procurement;

// AI context protocol (ADR-099): the purchase order / supplier on screen. Supplier contact and bank details are not handed to the model.

public sealed class PurchaseOrderContextResolver(PurchaseService purchases) : AiContextResolver
{
    public override string EntityType => "pur.PurchaseOrder";

    protected override async Task<AiToolResult> LoadAsync(long id, CancellationToken ct) =>
        new(AiContextSummary.Of(await purchases.GetOrderAsync(id, ct), "createdBy", "issuedBy"), DataClass.Internal);
}

public sealed class SupplierContextResolver(SupplierService suppliers) : AiContextResolver
{
    public override string EntityType => "pur.Supplier";

    protected override async Task<AiToolResult> LoadAsync(long id, CancellationToken ct) =>
        new(AiContextSummary.Of(await suppliers.GetAsync(id, ct), "contactName", "contactPhone", "email", "address", "bankName", "bankAccountNoMasked",
            "bankAccountName"), DataClass.Internal);
}
