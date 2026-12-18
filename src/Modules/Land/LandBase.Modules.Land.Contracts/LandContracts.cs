namespace LandBase.Modules.Land.Contracts;

/// <summary>Permissions of M03 slice 1 (05 §7 land.* / ivm.*; ADR-035).</summary>
public static class LandPermissions
{
    public const string ParcelView = "land.parcel.view";
    public const string ParcelManage = "land.parcel.manage";
    /// <summary>Verify a parcel's legal data against the original certificate, or mark it disputed (people only, not the author).</summary>
    public const string ParcelVerify = "land.parcel.verify";
    public const string CaseView = "ivm.case.view";
    public const string CaseManage = "ivm.case.manage";
    /// <summary>Approve an investment case in workflow INVESTMENT_CASE (people only, never the author).</summary>
    public const string CaseApprove = "ivm.case.approve";
}
