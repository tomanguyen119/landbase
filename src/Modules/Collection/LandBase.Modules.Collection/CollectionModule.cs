using LandBase.Modules.Collection.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using Microsoft.Extensions.DependencyInjection;

namespace LandBase.Modules.Collection;

/// <summary>M12 – registration (01 §3.1, ADR-019). Permissions as 05 §7 col./pay.</summary>
public static class CollectionModule
{
    public const string Code = "M12";

    public static IEnumerable<PermissionDefinition> Permissions() =>
    [
        new(CollectionPermissions.ScheduleView, Code, "Xem lịch thanh toán, đợt thanh toán của giao dịch"),
        new(CollectionPermissions.ReceiptView, Code, "Xem phiếu thu"),
        new(CollectionPermissions.ReceiptCreate, Code, "Ghi nhận tiền thu (chờ xác nhận), hủy phiếu chưa xác nhận", PermissionRisk.Sensitive),
        new(CollectionPermissions.ReceiptConfirm, Code, "Xác nhận phiếu thu của người khác (đối chiếu sao kê / quỹ) – phân bổ vào đợt", PermissionRisk.Critical,
            RequiresStepUp: true, HumanOnly: true),
    ];

    public static void Register(IModuleRegistry registry)
    {
        foreach (var p in Permissions()) registry.AddPermission(p);
    }

    public static IServiceCollection AddCollectionModule(this IServiceCollection services)
    {
        services.AddScoped<PaymentScheduleService>();
        services.AddScoped<IPaymentSchedules>(sp => sp.GetRequiredService<PaymentScheduleService>());
        services.AddScoped<ReceiptService>();
        return services;
    }

    /// <summary>Worker only: date-driven installment statuses (no other dependency).</summary>
    public static IServiceCollection AddCollectionJobs(this IServiceCollection services)
    {
        services.AddScheduledJob<InstallmentStatusJob>(InstallmentStatusJob.JobId, "15 17 * * *",
            "Trạng thái đợt thanh toán theo ngày (00:15 giờ VN): chưa đến hạn → đến hạn → quá hạn (03 §3.8)");
        return services;
    }
}
