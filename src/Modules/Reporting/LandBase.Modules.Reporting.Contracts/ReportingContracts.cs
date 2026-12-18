namespace LandBase.Modules.Reporting.Contracts;

/// <summary>Permissions of M01 slice 1 (05 §7 rpt.*; ADR-025).</summary>
public static class ReportingPermissions
{
    /// <summary>Open the executive dashboard; every figure on it also needs the permission of its source (07 §2 RequiredPermission).</summary>
    public const string DashboardView = "rpt.dashboard.view";
}
