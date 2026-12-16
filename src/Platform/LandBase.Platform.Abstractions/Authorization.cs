namespace LandBase.Platform.Abstractions;

/// <summary>
/// Permission check for the current actor (05-AUTHORIZATION §2). The full implementation (roles, multi-dimension scope, SoD, step-up)
/// is Platform.Authorization (F5); services depend only on this interface.
/// </summary>
public interface IPermissionChecker
{
    bool Has(string permissionCode);
    /// <summary>Throws FORBIDDEN when the actor lacks the permission.</summary>
    void Ensure(string permissionCode);
}

public static class PlatformPermissions
{
    public const string RuleView = "core.rule.view";
    public const string RuleManage = "core.rule.manage";
    public const string RuleApprove = "core.rule.approve";
}

/// <summary>
/// Fail-closed placeholder used until Platform.Authorization (F5) is wired: every permission is refused, so no protected
/// operation can run in a host that has no authorization yet.
/// </summary>
public sealed class DenyAllPermissionChecker : IPermissionChecker
{
    public bool Has(string permissionCode) => false;
    public void Ensure(string permissionCode) =>
        throw new LandBase.SharedKernel.ForbiddenException($"Quyền '{permissionCode}' chưa được cấp (chưa cấu hình phân quyền).");
}
