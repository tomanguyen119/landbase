namespace LandBase.Modules.Asset.Contracts;

/// <summary>Permissions of M16 slice 1 (05 §7 ast.*; ADR-033).</summary>
public static class AssetPermissions
{
    public const string AssetView = "ast.asset.view";
    /// <summary>Register assets, edit descriptive data, transfer (location / custodian / project), request disposal.</summary>
    public const string AssetManage = "ast.asset.manage";
    /// <summary>Approve a disposal in workflow ASSET_DISPOSAL (people only, never the requester).</summary>
    public const string DisposalApprove = "ast.disposal.approve";
    /// <summary>Set an asset's depreciation (useful life, start date, residual value) and prepare / recalculate / cancel a monthly run.</summary>
    public const string DepreciationPrepare = "ast.depreciation.prepare";
    /// <summary>Confirm a run prepared by someone else (final; its lines become journal drafts through posting rules).</summary>
    public const string DepreciationConfirm = "ast.depreciation.confirm";
}
