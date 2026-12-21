using LandBase.SharedKernel;

namespace LandBase.Platform.Abstractions;

/// <summary>
/// LD-031 (BQ-264): whether a business module of the enterprise configuration (ADR-112, core.BusinessModuleSetting) is turned on for the current
/// tenant. A module that is turned off keeps its data readable and its in-flight documents working (approve / reject / cancel / refund / receipt
/// confirmation / workflow actions are never blocked); only commands that START a new business document call <see cref="EnsureCanCreateAsync"/>.
/// Core modules are always on. Configuration only: it never changes a permission.
/// </summary>
public interface IModuleAvailability
{
    /// <summary>True when the module is on for the current tenant (unknown keys and core modules: true). Read once per request.</summary>
    Task<bool> IsEnabledAsync(string moduleKey, CancellationToken ct = default);

    /// <summary>Throws <see cref="ModuleDisabledException"/> (409 MODULE_DISABLED) when the module is turned off.</summary>
    Task EnsureCanCreateAsync(string moduleKey, CancellationToken ct = default);
}

/// <summary>409 MODULE_DISABLED: a new document of a business module that the tenant turned off (LD-031). Nothing was changed.</summary>
public sealed class ModuleDisabledException(string moduleKey, string moduleName)
    : AppException("MODULE_DISABLED",
        $"Phân hệ \"{moduleName}\" đang tắt nên không tạo được chứng từ mới. Dữ liệu cũ vẫn xem được và chứng từ đang xử lý vẫn tiếp tục; " +
        "liên hệ quản trị hệ thống nếu cần bật lại phân hệ.", 409,
        new Dictionary<string, string[]> { ["moduleKey"] = [moduleKey] })
{
    public string ModuleKey { get; } = moduleKey;
}
