namespace LandBase.Modules.Procurement.Contracts;

/// <summary>Permissions of M15 slice 1 (05 §7 pur.*; ADR-031).</summary>
public static class ProcurementPermissions
{
    public const string SupplierView = "pur.supplier.view";
    public const string SupplierManage = "pur.supplier.manage";
    /// <summary>See purchase requests, orders and receipts of the projects in scope.</summary>
    public const string RequestView = "pur.request.view";
    public const string RequestCreate = "pur.request.create";
    /// <summary>Approve purchase requests in workflow PURCHASE_REQUEST (people only, never the author).</summary>
    public const string RequestApprove = "pur.request.approve";
    /// <summary>Prepare purchase orders from approved requests; cancel / close them.</summary>
    public const string OrderCreate = "pur.order.create";
    /// <summary>Issue an order to the supplier (a commitment): a second person, people only.</summary>
    public const string OrderIssue = "pur.order.issue";
    /// <summary>Record goods / service receipts against issued orders.</summary>
    public const string ReceiptManage = "pur.receipt.manage";
}
