using LandBase.Modules.Procurement.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Modules.Procurement;

internal sealed class SupplierDirectory(IDbSession db) : RepositoryBase(db), ISupplierDirectory
{
    public Task<SupplierInfo?> GetAsync(long supplierId, CancellationToken ct = default) =>
        FirstAsync<SupplierInfo>("SELECT Id, LegalEntityId, SupplierName, Status FROM pur.Supplier WHERE Id = @supplierId AND IsDeleted = 0;", new { supplierId });
}

public sealed record VendorOrderDto(long Id, string OrderNo, long ProjectId, DateOnly OrderDate, DateOnly? ExpectedDate, decimal SubTotal, decimal VatAmount,
    decimal TotalAmount, string? Terms, string Status, DateTime? IssuedAt);
public sealed record VendorOrderLineDto(short Seq, string Description, string Unit, decimal Quantity, decimal UnitPrice, decimal ReceivedQuantity);
public sealed record VendorReceiptDto(string ReceiptNo, DateOnly ReceivedDate);
public sealed record VendorOrderDetail(VendorOrderDto Order, IReadOnlyList<VendorOrderLineDto> Lines, IReadOnlyList<VendorReceiptDto> Receipts);

/// <summary>
/// Vendor portal (ADR-046): the purchase orders the developer has issued to the signed-in supplier (drafts never shown), their lines with the
/// quantity received so far and the goods receipts. Read only: the supplier does not confirm, invoice or change anything here.
/// </summary>
public sealed class VendorPortal(IDbSession db, ICurrentUser me) : RepositoryBase(db)
{
    private const string Columns = "Id, OrderNo, ProjectId, OrderDate, ExpectedDate, SubTotal, VatAmount, TotalAmount, Terms, Status, IssuedAt";

    public async Task<IReadOnlyList<VendorOrderDto>> OrdersAsync(CancellationToken ct = default)
    {
        var supplierId = PortalAccess.Vendor(me);
        return (await QueryAsync<VendorOrderDto>($"""
            SELECT TOP (500) {Columns} FROM pur.PurchaseOrder
            WHERE SupplierId = @supplierId AND IsDeleted = 0 AND IssuedAt IS NOT NULL ORDER BY Id DESC;
            """, new { supplierId })).ToList();
    }

    public async Task<VendorOrderDetail> OrderAsync(long id, CancellationToken ct = default)
    {
        var supplierId = PortalAccess.Vendor(me);
        var o = await FirstAsync<VendorOrderDto>($"""
            SELECT {Columns} FROM pur.PurchaseOrder WHERE Id = @id AND SupplierId = @supplierId AND IsDeleted = 0 AND IssuedAt IS NOT NULL;
            """, new { id, supplierId }) ?? throw new NotFoundException("Đơn mua", id);
        var lines = (await QueryAsync<VendorOrderLineDto>("""
            SELECT Seq, Description, Unit, Quantity, UnitPrice, ReceivedQuantity FROM pur.PurchaseOrderLine WHERE OrderId = @id ORDER BY Seq;
            """, new { id })).ToList();
        var receipts = (await QueryAsync<VendorReceiptDto>("""
            SELECT ReceiptNo, ReceivedDate FROM pur.GoodsReceipt WHERE OrderId = @id AND IsDeleted = 0 ORDER BY ReceivedDate, Id;
            """, new { id })).ToList();
        return new VendorOrderDetail(o, lines, receipts);
    }
}
