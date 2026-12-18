using LandBase.Platform.Abstractions;
using LandBase.Platform.Rules.AdminUnits;
using LandBase.SharedKernel;

namespace LandBase.Api;

/// <summary>
/// /api/v1/core/admin-units – Vietnamese administrative units (ADR-093). Reading: any signed-in user (pickers, public national data).
/// Importing the official list: core.adminunit.import (preview → commit / discard).
/// </summary>
internal static class AdminUnitEndpoints
{
    public static void Map(WebApplication app)
    {
        var g = app.MapGroup("/api/v1/core/admin-units");
        g.MapGet("/provinces", async (DateOnly? asOf, HttpContext http, AdminUnitService s) => Envelope.Ok(http, await s.ProvincesAsync(asOf)));
        g.MapGet("/provinces/{code}/communes", async (string code, string? q, DateOnly? asOf, HttpContext http, AdminUnitService s) =>
            Envelope.Ok(http, await s.CommunesAsync(code, q, asOf)));
        // Checks stored codes for display ("mã cũ / không hợp lệ"), e.g. ?provinceCode=79&communeCode=26734.
        g.MapGet("/check", async (string? provinceCode, string? communeCode, DateOnly? asOf, HttpContext http, AdminUnitService s) =>
            Envelope.Ok(http, (await s.CheckAsync([(provinceCode, communeCode)], asOf, http.RequestAborted))[0]));
        g.MapGet("/releases", async (HttpContext http, AdminUnitService s) => Envelope.Ok(http, await s.ReleasesAsync()));
        g.MapGet("/export", async (DateOnly? asOf, HttpContext http, AdminUnitService s, IClock clock) =>
            Results.File(await s.ExportCsvAsync(asOf), "text/csv; charset=utf-8", $"don-vi-hanh-chinh-{asOf ?? clock.BusinessToday:yyyyMMdd}.csv"));

        g.MapGet("/imports", async (HttpContext http, AdminUnitService s) => Envelope.Ok(http, await s.ImportsAsync()));
        g.MapGet("/imports/{id:long}", async (long id, HttpContext http, AdminUnitService s) => Envelope.Ok(http, await s.GetImportAsync(id)));
        g.MapGet("/imports/{id:long}/rows", async (long id, string? changeKind, int? page, HttpContext http, AdminUnitService s) =>
            Envelope.Ok(http, await s.ImportRowsAsync(id, changeKind, page ?? 1)));
        g.MapPost("/imports", async (HttpContext http, AdminUnitService s) =>
        {
            if (!http.Request.HasFormContentType) throw ValidationException.For("file", "Gửi tệp bằng multipart/form-data.");
            var form = await http.Request.ReadFormAsync(http.RequestAborted);
            if (form.Files.Count != 1 || form.Files[0].Name != "file") throw ValidationException.For("file", "Gửi đúng một tệp trong trường 'file'.");
            var f = form.Files[0];
            if (f.Length > AdminUnitFile.MaxBytes) throw ValidationException.For("file", "Tệp vượt quá 10 MB.");
            string? Text(string k) => string.IsNullOrWhiteSpace(form[k]) ? null : form[k].ToString().Trim();
            T? Parse<T>(string k) where T : struct, IParsable<T> =>
                Text(k) is not { } t ? null : T.TryParse(t, System.Globalization.CultureInfo.InvariantCulture, out var x) ? x
                    : throw ValidationException.For(k, "Giá trị không hợp lệ.");
            using var ms = new MemoryStream();
            await f.CopyToAsync(ms, http.RequestAborted);
            var r = await s.PreviewAsync(new AdminUnitImportRequest(Text("sourceDocument"), Parse<DateOnly>("effectiveFrom"),
                Parse<int>("expectedProvinceCount"), Parse<int>("expectedCommuneCount"), Text("note")), f.FileName, ms.ToArray(), http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/core/admin-units/imports/{r.Id}", r);
        }).DisableAntiforgery().WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(AdminUnitFile.MaxBytes + 1024 * 1024));
        g.MapPost("/imports/{id:long}/commit", async (long id, HttpContext http, AdminUnitService s) =>
            Envelope.Ok(http, await s.CommitAsync(id, http.RequestAborted)));
        g.MapPost("/imports/{id:long}/discard", async (long id, HttpContext http, AdminUnitService s) =>
            Envelope.Ok(http, await s.DiscardAsync(id, http.RequestAborted)));
    }
}
