using LandBase.Modules.Reporting;
using LandBase.Modules.Reporting.Targets;
using LandBase.SharedKernel;

namespace LandBase.Api;

/// <summary>/api/v1/rpt – executive dashboard (07, ADR-025).</summary>
internal static class ReportingEndpoints
{
    public static void Map(WebApplication app)
    {
        var rpt = app.MapGroup("/api/v1/rpt");
        rpt.MapGet("/dashboard", async (long? projectId, DateOnly? from, DateOnly? to, HttpContext http, DashboardService svc) =>
            Envelope.Ok(http, await svc.GetAsync(projectId, from, to, http.RequestAborted)));
        // Expected cash flow (ADR-052): outstanding installments vs purchase commitments not yet received, by month.
        rpt.MapGet("/cash-flow", async (long? projectId, int? months, HttpContext http, CashFlowService svc) =>
            Envelope.Ok(http, await svc.GetAsync(projectId, months, http.RequestAborted)));
        // Plan vs actual cash flow (ADR-097): planned installments / purchase orders vs confirmed receipts / payments, by month.
        rpt.MapGet("/cash-flow/plan-actual", async (DateOnly? from, DateOnly? to, long? legalEntityId, long? projectId, string? costCode, HttpContext http,
            CashFlowService svc) => Envelope.Ok(http, await svc.PlanActualAsync(from, to, legalEntityId, projectId, costCode, http.RequestAborted)));

        // ADR-102: plans / targets (versioned, workflow TARGET_PLAN) and "vs target" for Report Studio.
        var targets = rpt.MapGroup("/targets");
        targets.MapGet("/metrics", (HttpContext http, TargetService svc) => Envelope.Ok(http, svc.Metrics()));
        targets.MapGet("/plans", async (string? status, HttpContext http, TargetService svc) => Envelope.Ok(http, await svc.ListAsync(status, http.RequestAborted)));
        targets.MapGet("/plans/{id:long}", async (long id, HttpContext http, TargetService svc) => Envelope.Ok(http, await svc.GetAsync(id, http.RequestAborted)));
        targets.MapPost("/plans", async (TargetPlanRequest body, HttpContext http, TargetService svc) =>
        {
            var r = await svc.CreateAsync(body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/rpt/targets/plans/{r.Id}", r);
        });
        targets.MapPut("/plans/{id:long}", async (long id, TargetPlanRequest body, HttpContext http, TargetService svc) =>
            Envelope.Ok(http, await svc.UpdateAsync(id, body, http.RequestAborted)));
        targets.MapPost("/plans/{id:long}/submit", async (long id, TargetAction body, HttpContext http, TargetService svc) =>
            Envelope.Ok(http, await svc.SubmitAsync(id, body, http.RequestAborted)));
        targets.MapPost("/plans/{id:long}/cancel", async (long id, TargetAction body, HttpContext http, TargetService svc) =>
            Envelope.Ok(http, await svc.CancelAsync(id, body, http.RequestAborted)));
        targets.MapPost("/plans/{id:long}/new-version", async (long id, HttpContext http, TargetService svc) =>
        {
            var r = await svc.NewVersionAsync(id, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/rpt/targets/plans/{r.Id}", r);
        });
        targets.MapPost("/import", async (HttpContext http, TargetService svc) =>
        {
            if (!http.Request.HasFormContentType) throw ValidationException.For("file", "Gửi tệp bằng multipart/form-data.");
            var form = await http.Request.ReadFormAsync(http.RequestAborted);
            if (form.Files.Count != 1 || form.Files[0].Name != "file") throw ValidationException.For("file", "Gửi đúng một tệp trong trường 'file'.");
            var f = form.Files[0];
            if (f.Length > TargetFile.MaxBytes) throw ValidationException.For("file", "Tệp vượt quá 5 MB.");
            long? le = long.TryParse(form["legalEntityId"], out var x) ? x : null;
            using var ms = new MemoryStream();
            await f.CopyToAsync(ms, http.RequestAborted);
            return Envelope.Ok(http, await svc.ParseImportAsync(le, form["periodType"].ToString(), f.FileName, ms.ToArray(), http.RequestAborted));
        }).DisableAntiforgery().WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(TargetFile.MaxBytes + 1024 * 1024));
        targets.MapGet("/achievement", async (string? metric, string? periodType, DateOnly? from, DateOnly? to, long? projectId, HttpContext http,
            TargetAchievementService svc) => Envelope.Ok(http, await svc.GetAsync(metric, periodType, from, to, projectId, http.RequestAborted)));

        // M19 Report Studio slice 1 (ADR-073): code-defined datasets, whitelisted query, saved reports, CSV export.
        var studio = rpt.MapGroup("/studio");
        studio.MapGet("/datasets", async (HttpContext http, StudioService svc) => Envelope.Ok(http, await svc.DatasetsAsync(http.RequestAborted)));
        studio.MapPost("/query", async (StudioQueryRequest body, HttpContext http, StudioService svc) =>
            Envelope.Ok(http, await svc.QueryAsync(body, http.RequestAborted)));
        studio.MapGet("/reports", async (HttpContext http, StudioService svc) => Envelope.Ok(http, await svc.ListAsync(http.RequestAborted)));
        studio.MapGet("/reports/{id:long}", async (long id, HttpContext http, StudioService svc) =>
            Envelope.Ok(http, await svc.GetAsync(id, http.RequestAborted)));
        studio.MapPost("/reports", async (SavedReportRequest body, HttpContext http, StudioService svc) =>
        {
            var r = await svc.CreateAsync(body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/rpt/studio/reports/{r.Id}", r);
        });
        studio.MapPut("/reports/{id:long}", async (long id, SavedReportRequest body, HttpContext http, StudioService svc) =>
            Envelope.Ok(http, await svc.UpdateAsync(id, body with { RowVersion = body.RowVersion ?? ProjectEndpoints.IfMatch(http) }, http.RequestAborted)));
        studio.MapDelete("/reports/{id:long}", async (long id, string? rowVersion, HttpContext http, StudioService svc) =>
        {
            await svc.DeleteAsync(id, rowVersion ?? ProjectEndpoints.IfMatch(http), http.RequestAborted);
            return Envelope.Ok(http, new { id, deleted = true });
        });
        // withCodes=true (ADR-096): each labelled column is exported as code + label.
        studio.MapGet("/reports/{id:long}/export.csv", async (long id, bool? withCodes, HttpContext http, StudioService svc) =>
        {
            var f = await svc.ExportCsvAsync(id, http.RequestAborted, withCodes == true);
            return Results.File(f.Content, "text/csv; charset=utf-8", f.FileName);
        });
        // Slice 2 (ADR-078): Excel export, scheduled e-mail delivery with a per-recipient log.
        studio.MapGet("/reports/{id:long}/export.xlsx", async (long id, bool? withCodes, HttpContext http, StudioService svc) =>
        {
            var f = await svc.ExportAsync(id, "XLSX", http.RequestAborted, withCodes == true);
            return Results.File(f.Content, f.ContentType, f.FileName);
        });
        studio.MapGet("/reports/{id:long}/schedule", async (long id, HttpContext http, ReportScheduleService svc) =>
            Envelope.Ok(http, await svc.GetAsync(id, http.RequestAborted)));
        studio.MapPut("/reports/{id:long}/schedule", async (long id, ReportScheduleRequest body, HttpContext http, ReportScheduleService svc) =>
            Envelope.Ok(http, await svc.SaveAsync(id, body, http.RequestAborted)));
        studio.MapDelete("/reports/{id:long}/schedule", async (long id, HttpContext http, ReportScheduleService svc) =>
        {
            await svc.DeleteAsync(id, http.RequestAborted);
            return Envelope.Ok(http, new { id, deleted = true });
        });
        // Receivable aging buckets of the tenant (ADR-096, BQ-171).
        app.MapGet("/api/v1/rpt/settings/aging", async (HttpContext http, StudioService svc) => Envelope.Ok(http, await svc.AgingSettingAsync(http.RequestAborted)));
        app.MapPut("/api/v1/rpt/settings/aging", async (AgingSettingRequest body, HttpContext http, StudioService svc) =>
            Envelope.Ok(http, await svc.SaveAgingSettingAsync(body, http.RequestAborted)));
        studio.MapPost("/reports/{id:long}/schedule/run", async (long id, HttpContext http, ReportScheduleService svc) =>
            Envelope.Ok(http, await svc.RunNowAsync(id, http.RequestAborted)));
    }
}
