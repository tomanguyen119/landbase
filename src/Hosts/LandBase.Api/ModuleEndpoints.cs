using LandBase.Modules.Project;
using LandBase.Modules.Property;
using LandBase.Modules.Property.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.SharedKernel;

namespace LandBase.Api;

/// <summary>/api/v1/prj – projects, phases, subdivisions, members (06 §3.5; milestones come with a later slice).</summary>
internal static class ProjectEndpoints
{
    public sealed record DeleteBody(string? RowVersion);

    public static void Map(WebApplication app)
    {
        var g = app.MapGroup("/api/v1/prj");
        g.MapGet("/projects", async (string? status, string? projectType, string? provinceCode, string? search, int? page, int? pageSize,
                HttpContext http, ProjectService svc) =>
            Envelope.Ok(http, await svc.ListAsync(new ProjectListQuery(status, projectType, provinceCode, search, page ?? 1, pageSize ?? 50,
                CustomFieldFilterParser.Parse(http.Request.Query.Select(kv => new KeyValuePair<string, string?>(kv.Key, kv.Value.ToString())))), http.RequestAborted)));
        g.MapGet("/projects/{id:long}", async (long id, HttpContext http, ProjectService svc) =>
            Envelope.Ok(http, await svc.GetAsync(id, http.RequestAborted)));
        g.MapPost("/projects", async (ProjectRequest body, HttpContext http, ProjectService svc) =>
        {
            var p = await svc.CreateAsync(body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/prj/projects/{p.Id}", p);
        }).RequiresModuleEnabled("project");
        g.MapPut("/projects/{id:long}", async (long id, ProjectRequest body, HttpContext http, ProjectService svc) =>
            Envelope.Ok(http, await svc.UpdateAsync(id, body, http.RequestAborted)));
        g.MapPost("/projects/{id:long}/status", async (long id, ProjectStatusRequest body, HttpContext http, ProjectService svc) =>
            Envelope.Ok(http, await svc.ChangeStatusAsync(id, body, http.RequestAborted)));
        g.MapDelete("/projects/{id:long}", async (long id, string? rowVersion, HttpContext http, ProjectService svc) =>
        {
            await svc.DeleteAsync(id, rowVersion ?? IfMatch(http), http.RequestAborted);
            return Envelope.Ok(http, new { id, deleted = true });
        });

        g.MapGet("/projects/{id:long}/phases", async (long id, HttpContext http, ProjectService svc) =>
            Envelope.Ok(http, await svc.ListPhasesAsync(id, http.RequestAborted)));
        g.MapPost("/projects/{id:long}/phases", async (long id, PhaseRequest body, HttpContext http, ProjectService svc) =>
        {
            var p = await svc.SavePhaseAsync(id, null, body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/prj/projects/{id}/phases/{p.Id}", p);
        });
        g.MapPut("/projects/{id:long}/phases/{phaseId:long}", async (long id, long phaseId, PhaseRequest body, HttpContext http, ProjectService svc) =>
            Envelope.Ok(http, await svc.SavePhaseAsync(id, phaseId, body, http.RequestAborted)));

        g.MapGet("/projects/{id:long}/subdivisions", async (long id, bool? tree, HttpContext http, ProjectService svc) =>
            Envelope.Ok(http, await svc.ListSubdivisionsAsync(id, tree ?? false, http.RequestAborted)));
        g.MapPost("/projects/{id:long}/subdivisions", async (long id, SubdivisionRequest body, HttpContext http, ProjectService svc) =>
        {
            var s = await svc.SaveSubdivisionAsync(id, null, body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/prj/projects/{id}/subdivisions/{s.Id}", s);
        });
        g.MapPut("/projects/{id:long}/subdivisions/{sid:long}", async (long id, long sid, SubdivisionRequest body, HttpContext http, ProjectService svc) =>
            Envelope.Ok(http, await svc.SaveSubdivisionAsync(id, sid, body, http.RequestAborted)));
        g.MapPut("/projects/{id:long}/subdivisions/{sid:long}/layout",
            async (long id, long sid, SubdivisionLayoutRequest body, HttpContext http, ProjectService svc) =>
            Envelope.Ok(http, await svc.SaveLayoutAsync(id, sid, body, http.RequestAborted)));

        g.MapGet("/projects/{id:long}/members", async (long id, HttpContext http, ProjectService svc) =>
            Envelope.Ok(http, await svc.ListMembersAsync(id, http.RequestAborted)));
        g.MapPost("/projects/{id:long}/members", async (long id, MemberRequest body, HttpContext http, ProjectService svc, IClock clock) =>
        {
            var m = await svc.AddMemberAsync(id, body, clock.BusinessToday, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/prj/projects/{id}/members/{m.Id}", m);
        });
        g.MapDelete("/projects/{id:long}/members/{memberId:long}", async (long id, long memberId, HttpContext http, ProjectService svc, IClock clock) =>
        {
            await svc.EndMemberAsync(id, memberId, clock.BusinessToday, http.RequestAborted);
            return Envelope.Ok(http, new { id = memberId, ended = true });
        });

        // ADR-113 (A02): the statuses a project may move to now (standard machine or the tenant's rule).
        g.MapGet("/projects/{id:long}/status-targets", async (long id, HttpContext http, ProjectService svc) =>
            Envelope.Ok(http, await svc.StatusTargetsAsync(id, http.RequestAborted)));

        // ADR-113 (A02): project lifecycle stages + gate checklist.
        g.MapGet("/projects/{id:long}/lifecycle", async (long id, HttpContext http, ProjectLifecycleService svc) =>
            Envelope.Ok(http, await svc.GetAsync(id, http.RequestAborted)));
        g.MapPost("/projects/{id:long}/lifecycle/init", async (long id, HttpContext http, ProjectLifecycleService svc) =>
            Envelope.Created(http, $"/api/v1/prj/projects/{id}/lifecycle", await svc.InitializeAsync(id, http.RequestAborted)));
        g.MapPost("/projects/{id:long}/lifecycle/stages", async (long id, StageRequest body, HttpContext http, ProjectLifecycleService svc) =>
        {
            var s = await svc.SaveStageAsync(id, null, body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/prj/projects/{id}/lifecycle/stages/{s.Id}", s);
        });
        g.MapPut("/projects/{id:long}/lifecycle/stages/{stageId:long}", async (long id, long stageId, StageRequest body, HttpContext http, ProjectLifecycleService svc) =>
            Envelope.Ok(http, await svc.SaveStageAsync(id, stageId, body, http.RequestAborted)));
        g.MapPost("/projects/{id:long}/lifecycle/stages/{stageId:long}/transition",
            async (long id, long stageId, StageTransitionRequest body, HttpContext http, ProjectLifecycleService svc) =>
                Envelope.Ok(http, await svc.TransitionAsync(id, stageId, body, http.RequestAborted)));
        g.MapPost("/projects/{id:long}/lifecycle/stages/{stageId:long}/checks",
            async (long id, long stageId, StageCheckRequest body, HttpContext http, ProjectLifecycleService svc) =>
            {
                var c = await svc.SaveCheckAsync(id, stageId, null, body, http.RequestAborted);
                return Envelope.Created(http, $"/api/v1/prj/projects/{id}/lifecycle/stages/{stageId}/checks/{c.Id}", c);
            });
        g.MapPut("/projects/{id:long}/lifecycle/stages/{stageId:long}/checks/{checkId:long}",
            async (long id, long stageId, long checkId, StageCheckRequest body, HttpContext http, ProjectLifecycleService svc) =>
                Envelope.Ok(http, await svc.SaveCheckAsync(id, stageId, checkId, body, http.RequestAborted)));
        g.MapPost("/projects/{id:long}/lifecycle/stages/{stageId:long}/checks/{checkId:long}/status",
            async (long id, long stageId, long checkId, StageCheckStatusRequest body, HttpContext http, ProjectLifecycleService svc) =>
                Envelope.Ok(http, await svc.SetCheckStatusAsync(id, stageId, checkId, body, http.RequestAborted)));
        // LD-041: a closed stage is corrected by a linked adjustment stage (never reopened); stage templates per project type.
        g.MapPost("/projects/{id:long}/lifecycle/stages/{stageId:long}/adjustment",
            async (long id, long stageId, StageAdjustmentRequest body, HttpContext http, ProjectLifecycleService svc) =>
            {
                var s = await svc.AdjustAsync(id, stageId, body, http.RequestAborted);
                return Envelope.Created(http, $"/api/v1/prj/projects/{id}/lifecycle/stages/{s.Id}", s);
            });
        g.MapGet("/stage-templates/{projectType}", async (string projectType, HttpContext http, StageTemplateService svc) =>
            Envelope.Ok(http, await svc.GetAsync(projectType, http.RequestAborted)));
        g.MapPost("/stage-templates/{projectType}/customize", async (string projectType, HttpContext http, StageTemplateService svc) =>
            Envelope.Ok(http, await svc.CustomizeAsync(projectType, http.RequestAborted)));
        g.MapPost("/stage-templates", async (StageTemplateRequest body, HttpContext http, StageTemplateService svc) =>
        {
            var s = await svc.SaveAsync(null, body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/prj/stage-templates/{body.ProjectType}", s);
        });
        g.MapPut("/stage-templates/stages/{stageId:long}", async (long stageId, StageTemplateRequest body, HttpContext http, StageTemplateService svc) =>
            Envelope.Ok(http, await svc.SaveAsync(stageId, body, http.RequestAborted)));
    }

    internal static string? IfMatch(HttpContext http) =>
        http.Request.Headers.IfMatch.ToString() is { Length: > 0 } v ? v.Trim('"') : null;
}

/// <summary>/api/v1/prop – property types, properties, status commands, inventory (06 §3.7 slice 1; price lists/policies/import later).</summary>
internal static class PropertyEndpoints
{
    public static void Map(WebApplication app)
    {
        var g = app.MapGroup("/api/v1/prop");
        g.MapGet("/property-types", async (HttpContext http, PropertyService svc) => Envelope.Ok(http, await svc.ListTypesAsync()));
        g.MapPost("/property-types", async (PropertyTypeRequest body, HttpContext http, PropertyService svc) =>
        {
            var t = await svc.SaveTypeAsync(null, body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/prop/property-types/{t.Id}", t);
        });
        g.MapPut("/property-types/{id:long}", async (long id, PropertyTypeRequest body, HttpContext http, PropertyService svc) =>
            Envelope.Ok(http, await svc.SaveTypeAsync(id, body, http.RequestAborted)));

        g.MapGet("/properties", async (HttpContext http, PropertyService svc) =>
            Envelope.Ok(http, await svc.ListAsync(ParseQuery(http.Request.Query), http.RequestAborted)));
        g.MapGet("/properties/{id:long}", async (long id, HttpContext http, PropertyService svc) =>
        {
            var p = await svc.GetAsync(id, http.RequestAborted);
            http.Response.Headers.ETag = $"\"{p.RowVersion}\"";
            return Envelope.Ok(http, p);
        });
        // ADR-103: bulk import of new properties (prop.property.import): preview checks every row and stores nothing; commit (same file) is all-or-nothing.
        g.MapGet("/properties/imports/template", (PropertyService svc) =>
            Results.File(svc.ImportTemplate(), "text/csv; charset=utf-8", "mau-nhap-san-pham.csv"));
        foreach (var (route, commit) in new[] { ("/properties/imports/preview", false), ("/properties/imports/commit", true) })
            g.MapPost(route, async (HttpContext http, PropertyService svc) =>
            {
                if (!http.Request.HasFormContentType) throw ValidationException.For("file", "Gửi tệp bằng multipart/form-data.");
                var form = await http.Request.ReadFormAsync(http.RequestAborted);
                if (form.Files.Count != 1 || form.Files[0].Name != "file") throw ValidationException.For("file", "Gửi đúng một tệp trong trường 'file'.");
                if (!long.TryParse(form["projectId"], out var projectId)) throw ValidationException.For("projectId", "Chọn dự án.");
                var f = form.Files[0];
                if (f.Length > PropertyService.ImportMaxBytes) throw ValidationException.For("file", "Tệp vượt quá 5 MB.");
                using var ms = new MemoryStream();
                await f.CopyToAsync(ms, http.RequestAborted);
                return Envelope.Ok(http, commit
                    ? await svc.CommitImportAsync(projectId, f.FileName, ms.ToArray(), http.RequestAborted)
                    : await svc.PreviewImportAsync(projectId, f.FileName, ms.ToArray(), http.RequestAborted));
            }).DisableAntiforgery().WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(PropertyService.ImportMaxBytes + 1024 * 1024));
        g.MapPost("/properties", async (PropertyRequest body, HttpContext http, PropertyService svc) =>
        {
            var p = await svc.CreateAsync(body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/prop/properties/{p.Id}", p);
        }).RequiresModuleEnabled("property");
        g.MapPut("/properties/{id:long}", async (long id, PropertyRequest body, HttpContext http, PropertyService svc) =>
            Envelope.Ok(http, await svc.UpdateAsync(id, body with { RowVersion = body.RowVersion ?? ProjectEndpoints.IfMatch(http) }, http.RequestAborted)));
        g.MapPost("/properties/{id:long}/lock", async (long id, LockRequest body, HttpContext http, PropertyService svc) =>
            Envelope.Ok(http, await svc.LockAsync(id, body, locked: true, http.RequestAborted)));
        g.MapPost("/properties/{id:long}/unlock", async (long id, LockRequest body, HttpContext http, PropertyService svc) =>
            Envelope.Ok(http, await svc.LockAsync(id, body, locked: false, http.RequestAborted)));
        // ADR-114: suspend / resume an unsold unit (prop.property.suspend, reason mandatory).
        g.MapPost("/properties/{id:long}/suspend", async (long id, LockRequest body, HttpContext http, PropertyService svc) =>
            Envelope.Ok(http, await svc.SuspendAsync(id, body, suspend: true, http.RequestAborted)));
        g.MapPost("/properties/{id:long}/resume", async (long id, LockRequest body, HttpContext http, PropertyService svc) =>
            Envelope.Ok(http, await svc.SuspendAsync(id, body, suspend: false, http.RequestAborted)));
        g.MapGet("/properties/{id:long}/status-history", async (long id, string? dimension, HttpContext http, PropertyService svc) =>
            Envelope.Ok(http, await svc.HistoryAsync(id, dimension, http.RequestAborted)));
        g.MapPost("/properties/{id:long}/status-changes", async (long id, StatusCommandRequest body, HttpContext http, PropertyService svc) =>
            Envelope.Ok(http, await svc.ChangeStatusAsync(id, body, http.RequestAborted)));
        g.MapPost("/properties/{id:long}/status-changes/preview", async (long id, StatusCommandRequest body, HttpContext http, PropertyService svc) =>
            Envelope.Ok(http, await svc.PreviewStatusAsync(id, body, http.RequestAborted)));

        g.MapGet("/inventory/grid", async (long projectId, long? subdivisionId, string? colorBy, HttpContext http, PropertyService svc) =>
            Envelope.Ok(http, await svc.GridAsync(projectId, subdivisionId, colorBy, http.RequestAborted)));
        g.MapGet("/inventory/summary", async (long projectId, string? dimension, HttpContext http, PropertyService svc) =>
            Envelope.Ok(http, await svc.SummaryAsync(projectId, dimension, http.RequestAborted)));
        g.MapGet("/status-catalog", async (HttpContext http, PropertyService svc) => Envelope.Ok(http, await svc.CatalogAsync()));

        // Price lists (03 §3.9) and release for sale.
        g.MapPost("/properties/release", async (ReleaseRequest body, HttpContext http, PriceListService svc) =>
            Envelope.Ok(http, await svc.ReleaseAsync(body, http.RequestAborted)));
        g.MapGet("/properties/{id:long}/price", async (long id, HttpContext http, PriceListService svc) =>
            Envelope.Ok(http, await svc.ActivePriceAsync(id, http.RequestAborted)));
        g.MapGet("/price-lists", async (long projectId, HttpContext http, PriceListService svc) =>
            Envelope.Ok(http, await svc.ListAsync(projectId, http.RequestAborted)));
        g.MapGet("/price-lists/{id:long}", async (long id, HttpContext http, PriceListService svc) =>
            Envelope.Ok(http, await svc.GetAsync(id, http.RequestAborted)));
        g.MapPost("/price-lists", async (PriceListRequest body, HttpContext http, PriceListService svc) =>
        {
            var l = await svc.SaveListAsync(null, body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/prop/price-lists/{l.Id}", l);
        }).RequiresModuleEnabled("pricing");
        g.MapPut("/price-lists/{id:long}", async (long id, PriceListRequest body, HttpContext http, PriceListService svc) =>
            Envelope.Ok(http, await svc.SaveListAsync(id, body with { RowVersion = body.RowVersion ?? ProjectEndpoints.IfMatch(http) }, http.RequestAborted)));
        g.MapPost("/price-lists/{id:long}/versions", async (long id, PriceVersionRequest body, HttpContext http, PriceListService svc) =>
        {
            var v = await svc.CreateVersionAsync(id, body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/prop/price-list-versions/{v.Id}", v);
        });
        g.MapGet("/price-list-versions/{vid:long}", async (long vid, HttpContext http, PriceListService svc) =>
            Envelope.Ok(http, await svc.GetVersionAsync(vid, http.RequestAborted)));
        g.MapPut("/price-list-versions/{vid:long}", async (long vid, PriceVersionRequest body, HttpContext http, PriceListService svc) =>
            Envelope.Ok(http, await svc.UpdateVersionAsync(vid, body with { RowVersion = body.RowVersion ?? ProjectEndpoints.IfMatch(http) }, http.RequestAborted)));
        g.MapGet("/price-list-versions/{vid:long}/lines", async (long vid, HttpContext http, PriceListService svc) =>
            Envelope.Ok(http, await svc.LinesAsync(vid, http.RequestAborted)));
        g.MapPost("/price-list-versions/{vid:long}/lines", async (long vid, PriceLinesRequest body, HttpContext http, PriceListService svc) =>
            Envelope.Ok(http, await svc.UpsertLinesAsync(vid, body, http.RequestAborted)));
        g.MapDelete("/price-list-versions/{vid:long}/lines/{propertyId:long}", async (long vid, long propertyId, HttpContext http, PriceListService svc) =>
            Envelope.Ok(http, await svc.DeleteLineAsync(vid, propertyId, http.RequestAborted)));
        g.MapPost("/price-list-versions/{vid:long}/recalculate", async (long vid, HttpContext http, PriceListService svc) =>
            Envelope.Ok(http, await svc.RecalculateAsync(vid, http.RequestAborted)));
        g.MapPost("/price-list-versions/{vid:long}/submit", async (long vid, PriceSubmitRequest body, HttpContext http, PriceListService svc) =>
            Envelope.Ok(http, await svc.SubmitAsync(vid, body, http.RequestAborted)));

        // Sales policies (03 §5) and payment plan templates (03 §2.6), approved through workflow.
        g.MapGet("/sales-policies", async (long projectId, string? status, HttpContext http, SalesPolicyService svc) =>
            Envelope.Ok(http, await svc.ListAsync(projectId, status, http.RequestAborted)));
        g.MapGet("/sales-policies/{id:long}", async (long id, HttpContext http, SalesPolicyService svc) =>
            Envelope.Ok(http, await svc.GetAsync(id, http.RequestAborted)));
        g.MapPost("/sales-policies", async (SalesPolicyRequest body, HttpContext http, SalesPolicyService svc) =>
        {
            var p = await svc.CreateAsync(body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/prop/sales-policies/{p.Id}", p);
        }).RequiresModuleEnabled("pricing");
        g.MapPut("/sales-policies/{id:long}", async (long id, SalesPolicyRequest body, HttpContext http, SalesPolicyService svc) =>
            Envelope.Ok(http, await svc.UpdateAsync(id, body with { RowVersion = body.RowVersion ?? ProjectEndpoints.IfMatch(http) }, http.RequestAborted)));
        g.MapPost("/sales-policies/{id:long}/versions", async (long id, HttpContext http, SalesPolicyService svc) =>
        {
            var p = await svc.NewVersionAsync(id, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/prop/sales-policies/{p.Id}", p);
        });
        g.MapPost("/sales-policies/{id:long}/submit", async (long id, CatalogActionRequest body, HttpContext http, SalesPolicyService svc) =>
            Envelope.Ok(http, await svc.SubmitAsync(id, body, http.RequestAborted)));
        g.MapPost("/sales-policies/{id:long}/retire", async (long id, CatalogActionRequest body, HttpContext http, SalesPolicyService svc) =>
            Envelope.Ok(http, await svc.RetireAsync(id, body, http.RequestAborted)));
        g.MapPost("/sales-policies/validate", (SalesPolicyRequest body, HttpContext http, IPermissionChecker permissions) =>
        {
            permissions.Ensure(PropertyPermissions.SalesPolicyView);
            return Envelope.Ok(http, SalesPolicyService.Validate(body.Condition, body.Calculation));
        });
        g.MapPost("/sales-policies/preview", async (PolicyPreviewRequest body, HttpContext http, SalesPolicyService svc) =>
            Envelope.Ok(http, await svc.PreviewAsync(body, http.RequestAborted)));

        g.MapGet("/payment-plan-templates", async (long projectId, string? status, HttpContext http, PaymentPlanService svc) =>
            Envelope.Ok(http, await svc.ListAsync(projectId, status, http.RequestAborted)));
        // ADR-089: the due term suggested for a line of a payment method (nothing stored).
        g.MapGet("/payment-plan-templates/due-term-suggestion", async (long projectId, string? triggerType, int? daysOffset, DateOnly? fixedDate,
                string? milestoneCode, HttpContext http, PaymentPlanService svc) =>
            Envelope.Ok(http, new { text = await svc.SuggestDueTermAsync(projectId, triggerType, daysOffset, fixedDate, milestoneCode, http.RequestAborted) }));
        // BQ-185 / BQ-186 (ADR-090): due-term phrases of the tenant and whether a penalty policy is required (read-only; edited in catalogues / rules).
        g.MapGet("/payment-plan-templates/settings", async (long projectId, HttpContext http, PaymentPlanService svc) =>
            Envelope.Ok(http, await svc.SettingsAsync(projectId, http.RequestAborted)));
        // ADR-092: price formulas (group PRICE_BY_PAYMENT_METHOD) a payment method of the project may reference.
        g.MapGet("/payment-plan-templates/price-formulas", async (long projectId, HttpContext http, PaymentPlanService svc) =>
            Envelope.Ok(http, await svc.PriceFormulasAsync(projectId, http.RequestAborted)));
        g.MapGet("/payment-plan-templates/{id:long}", async (long id, HttpContext http, PaymentPlanService svc) =>
            Envelope.Ok(http, await svc.GetAsync(id, http.RequestAborted)));
        g.MapPost("/payment-plan-templates", async (PaymentPlanRequest body, HttpContext http, PaymentPlanService svc) =>
        {
            var t = await svc.CreateAsync(body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/prop/payment-plan-templates/{t.Id}", t);
        }).RequiresModuleEnabled("pricing");
        g.MapPut("/payment-plan-templates/{id:long}", async (long id, PaymentPlanRequest body, HttpContext http, PaymentPlanService svc) =>
            Envelope.Ok(http, await svc.UpdateAsync(id, body with { RowVersion = body.RowVersion ?? ProjectEndpoints.IfMatch(http) }, http.RequestAborted)));
        g.MapPost("/payment-plan-templates/{id:long}/versions", async (long id, HttpContext http, PaymentPlanService svc) =>
        {
            var t = await svc.NewVersionAsync(id, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/prop/payment-plan-templates/{t.Id}", t);
        });
        g.MapPost("/payment-plan-templates/{id:long}/submit", async (long id, CatalogActionRequest body, HttpContext http, PaymentPlanService svc) =>
            Envelope.Ok(http, await svc.SubmitAsync(id, body, http.RequestAborted)));
        g.MapPost("/payment-plan-templates/{id:long}/retire", async (long id, CatalogActionRequest body, HttpContext http, PaymentPlanService svc) =>
            Envelope.Ok(http, await svc.RetireAsync(id, body, http.RequestAborted)));
        g.MapPost("/payment-plan-templates/{id:long}/cap-check", async (long id, SchedulePreviewRequest body, HttpContext http, PaymentPlanService svc) =>
            Envelope.Ok(http, await svc.PreviewAsync(id, body, http.RequestAborted)));
    }

    private static readonly Dictionary<string, string> StatusParams = new(StringComparer.OrdinalIgnoreCase)
    {
        ["salesStatus"] = StatusDimensions.Sales, ["paymentStatus"] = StatusDimensions.Payment, ["constructionStatus"] = StatusDimensions.Construction,
        ["handoverStatus"] = StatusDimensions.Handover, ["legalStatus"] = StatusDimensions.Legal, ["occupancyStatus"] = StatusDimensions.Occupancy,
        ["warrantyStatus"] = StatusDimensions.Warranty,
    };

    private static PropertyListQuery ParseQuery(IQueryCollection q)
    {
        static long? Long(string? s, string field) => string.IsNullOrEmpty(s) ? null
            : long.TryParse(s, out var v) ? v : throw ValidationException.For(field, "Không phải số.");
        static decimal? Dec(string? s, string field) => string.IsNullOrEmpty(s) ? null
            : decimal.TryParse(s, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v
            : throw ValidationException.For(field, "Không phải số.");
        static bool? Bool(string? s, string field) => string.IsNullOrEmpty(s) ? null
            : bool.TryParse(s, out var v) ? v : throw ValidationException.For(field, "Giá trị true/false.");
        var statuses = new Dictionary<string, string[]>();
        foreach (var (param, dimension) in StatusParams)
            if (q.TryGetValue(param, out var values))
                statuses[dimension] = values.SelectMany(v => (v ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    .Select(v => v.ToUpperInvariant()).Distinct().ToArray();
        var bedrooms = Long(q["bedrooms"], "bedrooms");
        return new PropertyListQuery(Long(q["projectId"], "projectId"), Long(q["subdivisionId"], "subdivisionId"), Long(q["propertyTypeId"], "propertyTypeId"),
            q["direction"].ToString() is { Length: > 0 } d ? d.ToUpperInvariant() : null, bedrooms is null ? null : (short)Math.Clamp(bedrooms.Value, 0, 99),
            q["floorNo"].ToString() is { Length: > 0 } f ? f : null, Dec(q["netAreaM2From"], "netAreaM2From"), Dec(q["netAreaM2To"], "netAreaM2To"),
            q["search"].ToString() is { Length: > 0 } s ? s : null, statuses, Bool(q["hasOpenDefects"], "hasOpenDefects"),
            q["sort"].ToString() is { Length: > 0 } so ? so : null, (int)(Long(q["page"], "page") ?? 1), (int)(Long(q["pageSize"], "pageSize") ?? 50),
            CustomFieldFilterParser.Parse(q.Select(kv => new KeyValuePair<string, string?>(kv.Key, kv.Value.ToString()))));
    }
}
