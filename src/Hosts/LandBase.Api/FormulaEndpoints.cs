using LandBase.Platform.Formulas;
using LandBase.SharedKernel;

namespace LandBase.Api;

/// <summary>/api/v1/core/formulas – dynamic formula engine (ADR-091): dictionary, formulas, versions, confirmation (ADR-092), simulator, snapshots.</summary>
internal static class FormulaEndpoints
{
    public sealed record RollbackBody(DateOnly? EffectiveFrom);
    public sealed record CopySampleBody(string? FormulaCode, DateOnly? EffectiveFrom);

    public static void Map(WebApplication app)
    {
        var g = app.MapGroup("/api/v1/core/formulas");
        g.MapGet("/catalog", (HttpContext http, FormulaQueries q) => Envelope.Ok(http, q.Catalog()));

        // Variable dictionary
        g.MapGet("/variables", async (bool? includeInactive, HttpContext http, FormulaQueries q) =>
            Envelope.Ok(http, await q.VariablesAsync(includeInactive ?? false)));
        g.MapPost("/variables", async (VariableRequest body, HttpContext http, FormulaAdministration a) =>
        {
            var v = await a.CreateVariableAsync(body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/core/formulas/variables/{v.Id}", v);
        });
        g.MapPut("/variables/{id:long}", async (long id, VariableRequest body, HttpContext http, FormulaAdministration a) =>
            Envelope.Ok(http, await a.UpdateVariableAsync(id, body, http.RequestAborted)));
        g.MapPost("/variables/{id:long}/deactivate", async (long id, HttpContext http, FormulaAdministration a) =>
            Envelope.Ok(http, await a.SetVariableActiveAsync(id, false, http.RequestAborted)));
        g.MapPost("/variables/{id:long}/activate", async (long id, HttpContext http, FormulaAdministration a) =>
            Envelope.Ok(http, await a.SetVariableActiveAsync(id, true, http.RequestAborted)));

        // Syntax check, simulator, comparison, edge cases (read only – nothing stored)
        g.MapPost("/validate", async (ValidateRequest body, HttpContext http, FormulaSimulator s) => Envelope.Ok(http, await s.ValidateAsync(body)));
        g.MapPost("/simulate", async (SimulateRequest body, HttpContext http, FormulaSimulator s) =>
            Envelope.Ok(http, await s.SimulateAsync(body, http.RequestAborted)));
        g.MapPost("/compare", async (CompareRequest body, HttpContext http, FormulaSimulator s) =>
            Envelope.Ok(http, await s.CompareAsync(body, http.RequestAborted)));
        g.MapPost("/edge-cases", async (SimulateRequest body, HttpContext http, FormulaSimulator s) =>
            Envelope.Ok(http, await s.EdgeCasesAsync(body, http.RequestAborted)));

        // Illustrative samples – copied only as a DRAFT
        g.MapPost("/samples/{code}/copy", async (string code, CopySampleBody? body, HttpContext http, FormulaAdministration a) =>
        {
            var f = await a.CopySampleAsync(code, body?.FormulaCode, body?.EffectiveFrom, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/core/formulas/{f.Id}", f);
        });

        // Evaluation snapshots
        g.MapGet("/snapshots", async (string? formulaCode, string? sourceType, long? sourceId, int? take, HttpContext http, FormulaQueries q) =>
            Envelope.Ok(http, await q.SnapshotsAsync(formulaCode, sourceType, sourceId, take ?? 100)));
        g.MapGet("/snapshots/{id:long}", async (long id, HttpContext http, FormulaQueries q) => Envelope.Ok(http, await q.SnapshotAsync(id)));
        g.MapPost("/snapshots/{id:long}/replay", async (long id, HttpContext http, FormulaSimulator s) => Envelope.Ok(http, await s.ReplayAsync(id)));

        // Versions
        g.MapGet("/versions/{id:long}", async (long id, HttpContext http, FormulaQueries q) => Envelope.Ok(http, await q.VersionAsync(id)));
        g.MapPut("/versions/{id:long}", async (long id, VersionRequest body, HttpContext http, FormulaAdministration a) =>
            Envelope.Ok(http, await a.UpdateVersionAsync(id, body, http.RequestAborted)));
        g.MapDelete("/versions/{id:long}", async (long id, HttpContext http, FormulaAdministration a) =>
        {
            await a.DeleteDraftAsync(id, http.RequestAborted);
            return Envelope.Ok(http, new { id, deleted = true });
        });
        // ADR-092: "Xác nhận" – the draft applies at once (no approval workflow); confirmer and time kept in the version history and audit.
        g.MapPost("/versions/{id:long}/confirm", async (long id, HttpContext http, FormulaAdministration a) =>
            Envelope.Ok(http, await a.ConfirmAsync(id, http.RequestAborted)));
        // ADR-094 (BQ-202): "cho hết hiệu lực" with a reason and the first day it no longer applies (never back-dated); refused while in use without a successor.
        g.MapPost("/versions/{id:long}/expire", async (long id, RetireVersionRequest? body, HttpContext http, FormulaAdministration a) =>
            Envelope.Ok(http, await a.ExpireAsync(id, body, http.RequestAborted)));
        g.MapPost("/versions/{id:long}/rollback", async (long id, RollbackBody? body, HttpContext http, FormulaAdministration a) =>
        {
            var v = await a.RollbackAsync(id, body?.EffectiveFrom, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/core/formulas/versions/{v.Id}", v);
        });

        // Formulas
        g.MapGet("", async (string? group, string? search, HttpContext http, FormulaQueries q, IClock clock) =>
            Envelope.Ok(http, await q.FormulasAsync(group, search, clock.BusinessToday)));
        g.MapPost("", async (FormulaRequest body, HttpContext http, FormulaAdministration a) =>
        {
            var f = await a.CreateFormulaAsync(body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/core/formulas/{f.Id}", f);
        });
        g.MapGet("/{id:long}", async (long id, HttpContext http, FormulaQueries q) => Envelope.Ok(http, await q.FormulaAsync(id)));
        g.MapPut("/{id:long}", async (long id, FormulaRequest body, HttpContext http, FormulaAdministration a) =>
            Envelope.Ok(http, await a.UpdateFormulaAsync(id, body, http.RequestAborted)));
        g.MapPost("/{id:long}/versions", async (long id, VersionRequest body, HttpContext http, FormulaAdministration a) =>
        {
            var v = await a.CreateVersionAsync(id, body, null, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/core/formulas/versions/{v.Id}", v);
        });
    }
}
