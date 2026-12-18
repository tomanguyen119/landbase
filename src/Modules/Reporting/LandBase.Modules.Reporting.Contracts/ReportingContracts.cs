namespace LandBase.Modules.Reporting.Contracts;

/// <summary>Permissions of M01 slice 1 (05 §7 rpt.*; ADR-025) and of the M19 Report Studio slice 1 (ADR-073).</summary>
public static class ReportingPermissions
{
    /// <summary>Open the executive dashboard; every figure on it also needs the permission of its source (07 §2 RequiredPermission).</summary>
    public const string DashboardView = "rpt.dashboard.view";
    /// <summary>Report Studio: run queries and open saved reports; each dataset also needs the permission of its source.</summary>
    public const string ReportView = "rpt.report.view";
    /// <summary>Report Studio: save own reports (edit / delete only one's own).</summary>
    public const string ReportManage = "rpt.report.manage";
    /// <summary>Report Studio: export a saved report as CSV (audited).</summary>
    public const string ReportExport = "rpt.report.export";
}
