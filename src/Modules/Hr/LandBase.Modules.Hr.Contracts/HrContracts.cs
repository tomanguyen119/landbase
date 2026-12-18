namespace LandBase.Modules.Hr.Contracts;

/// <summary>Permissions of M02 HR slice 1 – organisation only (ADR-074).</summary>
public static class HrPermissions
{
    /// <summary>See departments, positions and employee profiles of the legal entities of the working context.</summary>
    public const string OrgView = "hr.org.view";
    /// <summary>Create / change departments (tree, head), positions and employee profiles (department, position, direct manager, status).
    /// Sensitive: department heads and managers become approvers of DEPARTMENT_HEAD / DIRECT_MANAGER workflow steps.</summary>
    public const string OrgManage = "hr.org.manage";
}
