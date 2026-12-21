using LandBase.Modules.Land;
using LandBase.Modules.Land.Analytics;
using LandBase.SharedKernel;

namespace LandBase.Api;

/// <summary>/api/v1/land – parcels (second-person legal verification); /api/v1/ivm – investment cases (workflow INVESTMENT_CASE) (ADR-035).</summary>
internal static class LandEndpoints
{
    public static void Map(WebApplication app)
    {
        var land = app.MapGroup("/api/v1/land");
        land.MapGet("/parcels", async (string? legalStatus, long? projectId, string? q, HttpContext http, ParcelService svc) =>
            Envelope.Ok(http, await svc.ListAsync(legalStatus, projectId, q, http.RequestAborted)));
        land.MapGet("/parcels/{id:long}", async (long id, HttpContext http, ParcelService svc) => Envelope.Ok(http, await svc.GetAsync(id, http.RequestAborted)));
        land.MapPost("/parcels", async (ParcelInput body, HttpContext http, ParcelService svc) =>
        {
            var r = await svc.CreateAsync(body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/land/parcels/{r.Id}", r);
        }).RequiresModuleEnabled("land");
        land.MapPut("/parcels/{id:long}", async (long id, ParcelInput body, HttpContext http, ParcelService svc) =>
            Envelope.Ok(http, await svc.UpdateAsync(id, body, http.RequestAborted)));
        land.MapPost("/parcels/{id:long}/verify", async (long id, ParcelAction body, HttpContext http, ParcelService svc) =>
            Envelope.Ok(http, await svc.VerifyAsync(id, body, http.RequestAborted)));
        land.MapPost("/parcels/{id:long}/dispute", async (long id, ParcelAction body, HttpContext http, ParcelService svc) =>
            Envelope.Ok(http, await svc.MarkDisputedAsync(id, body, http.RequestAborted)));

        var ivm = app.MapGroup("/api/v1/ivm");
        ivm.MapGet("/cases", async (string? status, long? projectId, HttpContext http, InvestmentService svc) =>
            Envelope.Ok(http, await svc.ListAsync(status, http.RequestAborted, projectId)));
        ivm.MapGet("/cases/{id:long}", async (long id, HttpContext http, InvestmentService svc) => Envelope.Ok(http, await svc.GetAsync(id, http.RequestAborted)));
        ivm.MapPost("/cases", async (CaseInput body, HttpContext http, InvestmentService svc) =>
        {
            var r = await svc.CreateAsync(body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/ivm/cases/{r.Id}", r);
        }).RequiresModuleEnabled("investment");
        ivm.MapPut("/cases/{id:long}", async (long id, CaseInput body, HttpContext http, InvestmentService svc) =>
            Envelope.Ok(http, await svc.UpdateAsync(id, body, http.RequestAborted)));
        ivm.MapPost("/cases/{id:long}/submit", async (long id, CaseAction body, HttpContext http, InvestmentService svc) =>
            Envelope.Ok(http, await svc.SubmitAsync(id, body, http.RequestAborted)));
        ivm.MapPost("/cases/{id:long}/link-project", async (long id, CaseLinkProject body, HttpContext http, InvestmentService svc) =>
            Envelope.Ok(http, await svc.LinkProjectAsync(id, body, http.RequestAborted)));   // A02 / ADR-113
        ivm.MapPost("/cases/{id:long}/cancel", async (long id, CaseAction body, HttpContext http, InvestmentService svc) =>
            Envelope.Ok(http, await svc.CancelAsync(id, body, http.RequestAborted)));

        // ADR-102: cash-flow schedule, computed analytics (snapshots frozen on approval), comparison of cases.
        ivm.MapGet("/cases/{id:long}/cashflow", async (long id, HttpContext http, InvestmentAnalyticsService svc) =>
            Envelope.Ok(http, await svc.GetCashFlowAsync(id, http.RequestAborted)));
        ivm.MapPut("/cases/{id:long}/cashflow", async (long id, CashFlowRequest body, HttpContext http, InvestmentAnalyticsService svc) =>
            Envelope.Ok(http, await svc.SaveCashFlowAsync(id, body, http.RequestAborted)));
        ivm.MapPost("/cases/{id:long}/cashflow/import", async (long id, HttpContext http, InvestmentAnalyticsService svc) =>
        {
            if (!http.Request.HasFormContentType) throw ValidationException.For("file", "Gửi tệp bằng multipart/form-data.");
            var form = await http.Request.ReadFormAsync(http.RequestAborted);
            if (form.Files.Count != 1 || form.Files[0].Name != "file") throw ValidationException.For("file", "Gửi đúng một tệp trong trường 'file'.");
            var f = form.Files[0];
            if (f.Length > CashFlowFile.MaxBytes) throw ValidationException.For("file", "Tệp vượt quá 5 MB.");
            using var ms = new MemoryStream();
            await f.CopyToAsync(ms, http.RequestAborted);
            return Envelope.Ok(http, await svc.ParseImportAsync(id, f.FileName, ms.ToArray(), http.RequestAborted));
        }).DisableAntiforgery().WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(CashFlowFile.MaxBytes + 1024 * 1024));
        ivm.MapPost("/cases/{id:long}/analytics/compute", async (long id, ComputeRequest body, HttpContext http, InvestmentAnalyticsService svc) =>
            Envelope.Ok(http, await svc.ComputeAsync(id, body, http.RequestAborted)));
        ivm.MapGet("/cases/{id:long}/analytics", async (long id, HttpContext http, InvestmentAnalyticsService svc) =>
            Envelope.Ok(http, await svc.GetAnalyticsAsync(id, http.RequestAborted)));
        ivm.MapGet("/analytics/compare", async (string? caseIds, HttpContext http, InvestmentAnalyticsService svc) =>
            Envelope.Ok(http, await svc.CompareAsync((caseIds ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(x => long.TryParse(x, out var v) ? v : throw ValidationException.For("caseIds", "Danh sách id phương án, cách nhau dấu phẩy.")).ToList(),
                http.RequestAborted)));
    }
}
