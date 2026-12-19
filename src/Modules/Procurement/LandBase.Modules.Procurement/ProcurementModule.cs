using LandBase.Platform.AI.Abstractions;
using LandBase.Modules.Procurement.Contracts;
using LandBase.Platform.Abstractions;
using Microsoft.Extensions.DependencyInjection;

namespace LandBase.Modules.Procurement;

/// <summary>M15 – registration (01 §3.1, ADR-031). Permissions as 05 §7 pur.*.</summary>
public static class ProcurementModule
{
    public const string Code = "M15";

    public static IEnumerable<PermissionDefinition> Permissions() =>
    [
        new(ProcurementPermissions.SupplierView, Code, "Xem nhà cung cấp"),
        new(ProcurementPermissions.SupplierManage, Code, "Thêm / sửa / chặn nhà cung cấp", PermissionRisk.Sensitive),
        new(ProcurementPermissions.SupplierBankRequest, Code, "Đề nghị đổi tài khoản ngân hàng của nhà cung cấp (chờ người khác duyệt)", PermissionRisk.Sensitive),
        new(ProcurementPermissions.SupplierBankApprove, Code,
            "Duyệt đổi tài khoản ngân hàng nhà cung cấp (không phải người đề nghị, không phải người tạo tài khoản cổng của nhà cung cấp đó)",
            PermissionRisk.Critical, RequiresStepUp: true, HumanOnly: true),
        new(ProcurementPermissions.RequestView, Code, "Xem đề nghị mua, đơn mua hàng, phiếu nhận hàng của dự án"),
        new(ProcurementPermissions.RequestCreate, Code, "Lập, trình, hủy đề nghị mua", PermissionRisk.Sensitive),
        new(ProcurementPermissions.RequestApprove, Code, "Duyệt đề nghị mua (không phải người lập)", PermissionRisk.Critical, HumanOnly: true),
        new(ProcurementPermissions.OrderCreate, Code, "Lập đơn mua hàng từ đề nghị đã duyệt; hủy / đóng đơn", PermissionRisk.Sensitive),
        new(ProcurementPermissions.OrderIssue, Code, "Phát hành đơn mua hàng cho nhà cung cấp (người thứ hai, cam kết chi)", PermissionRisk.Critical,
            RequiresStepUp: true, HumanOnly: true),
        new(ProcurementPermissions.ReceiptManage, Code, "Ghi nhận nhận hàng / nghiệm thu dịch vụ theo đơn", PermissionRisk.Sensitive),
        new(ProcurementPermissions.InvoiceReview, Code, "Xem xét hóa đơn nhà cung cấp gửi qua cổng (chứng từ đủ / từ chối); không ghi sổ, không thanh toán",
            PermissionRisk.Sensitive),
    ];

    public static void Register(IModuleRegistry registry)
    {
        foreach (var p in Permissions()) registry.AddPermission(p);
        registry.AddWorkflowDocumentType(RequestWorkflowHandler.Registration);
    }

    public static IServiceCollection AddProcurementModule(this IServiceCollection services)
    {
        services.AddScoped<SupplierService>();
        services.AddScoped<SupplierBankChangeService>();
        services.AddScoped<PurchaseService>();
        services.AddScoped<LandBase.Modules.Accounting.Contracts.IPostingSource, GoodsReceiptPostingSource>();
        services.AddScoped<IAiTool, OrderListTool>();
        services.AddScoped<IAiContextEntityResolver, PurchaseOrderContextResolver>();
        services.AddScoped<IAiContextEntityResolver, SupplierContextResolver>();
        services.AddScoped<IProcurementCommitments, ProcurementCommitments>();
        services.AddScoped<ISupplierDirectory, SupplierDirectory>();
        services.AddScoped<VendorPortal>();
        services.AddScoped<SupplierInvoiceService>();
        services.AddScoped<IWorkflowDocumentHandler, RequestWorkflowHandler>();
        return services;
    }
}
