namespace LandBase.Modules.Asset.Contracts;

/// <summary>Permissions of M16 slice 1 (05 §7 ast.*; ADR-033).</summary>
public static class AssetPermissions
{
    public const string AssetView = "ast.asset.view";
    /// <summary>Register assets, edit descriptive data, transfer (location / custodian / project), request disposal.</summary>
    public const string AssetManage = "ast.asset.manage";
    /// <summary>Approve a disposal in workflow ASSET_DISPOSAL (people only, never the requester).</summary>
    public const string DisposalApprove = "ast.disposal.approve";
}
