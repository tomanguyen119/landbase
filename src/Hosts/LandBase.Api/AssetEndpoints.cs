using LandBase.Modules.Asset;

namespace LandBase.Api;

/// <summary>/api/v1/ast – asset register, transfers, disposal through workflow ASSET_DISPOSAL (ADR-033).</summary>
internal static class AssetEndpoints
{
    public static void Map(WebApplication app)
    {
        var ast = app.MapGroup("/api/v1/ast");

        ast.MapGet("/assets", async (string? status, string? category, long? projectId, long? custodianUserId, string? q, int? page, int? pageSize, HttpContext http,
            AssetService svc) => Envelope.Ok(http, await svc.ListAsync(status, category, projectId, custodianUserId, q, page ?? 1, pageSize ?? 50, http.RequestAborted)));
        ast.MapGet("/assets/{id:long}", async (long id, HttpContext http, AssetService svc) => Envelope.Ok(http, await svc.GetAsync(id, http.RequestAborted)));
        ast.MapPost("/assets", async (AssetInput body, HttpContext http, AssetService svc) =>
        {
            var r = await svc.RegisterAsync(body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/ast/assets/{r.Id}", r);
        }).RequiresModuleEnabled("asset");
        ast.MapPut("/assets/{id:long}", async (long id, AssetInput body, HttpContext http, AssetService svc) =>
            Envelope.Ok(http, await svc.UpdateAsync(id, body, http.RequestAborted)));
        // Depreciation (ADR-042).
        ast.MapGet("/assets/{id:long}/depreciation", async (long id, HttpContext http, DepreciationService svc) =>
            Envelope.Ok(http, await svc.AssetDepreciationAsync(id, http.RequestAborted)));
        ast.MapPut("/assets/{id:long}/depreciation", async (long id, DepreciationSetupInput body, HttpContext http, DepreciationService svc) =>
            Envelope.Ok(http, await svc.SetupAsync(id, body, http.RequestAborted)));
        ast.MapGet("/depreciation-runs", async (HttpContext http, DepreciationService svc) => Envelope.Ok(http, await svc.ListRunsAsync(http.RequestAborted)));
        ast.MapGet("/depreciation-runs/{id:long}", async (long id, HttpContext http, DepreciationService svc) =>
            Envelope.Ok(http, await svc.GetRunAsync(id, http.RequestAborted)));
        ast.MapPost("/depreciation-runs", async (RunInput body, HttpContext http, DepreciationService svc) =>
            Envelope.Ok(http, await svc.PrepareAsync(body, http.RequestAborted)));
        ast.MapPost("/depreciation-runs/{id:long}/confirm", async (long id, RunActionInput body, HttpContext http, DepreciationService svc) =>
            Envelope.Ok(http, await svc.ConfirmAsync(id, body, http.RequestAborted)));
        ast.MapPost("/depreciation-runs/{id:long}/cancel", async (long id, RunActionInput body, HttpContext http, DepreciationService svc) =>
            Envelope.Ok(http, await svc.CancelAsync(id, body, http.RequestAborted)));
        ast.MapPost("/assets/{id:long}/transfer", async (long id, TransferInput body, HttpContext http, AssetService svc) =>
            Envelope.Ok(http, await svc.TransferAsync(id, body, http.RequestAborted)));
        ast.MapPost("/assets/{id:long}/dispose", async (long id, DisposalInput body, HttpContext http, AssetService svc) =>
            Envelope.Ok(http, await svc.RequestDisposalAsync(id, body, http.RequestAborted)));
        ast.MapPost("/assets/{id:long}/withdraw-disposal", async (long id, DisposalInput body, HttpContext http, AssetService svc) =>
            Envelope.Ok(http, await svc.WithdrawDisposalAsync(id, body, http.RequestAborted)));
    }
}
