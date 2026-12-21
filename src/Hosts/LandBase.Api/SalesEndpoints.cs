using LandBase.Modules.Sales;

namespace LandBase.Api;

/// <summary>/api/v1/sal – holds, transactions, quotations, deposits (06 §3.10, ADR-017), cancellations and unit swaps (ADR-018).</summary>
internal static class SalesEndpoints
{
    public static void Map(WebApplication app)
    {
        var g = app.MapGroup("/api/v1/sal");

        g.MapGet("/holds", async (string? status, bool? mine, long? projectId, int? page, int? pageSize, HttpContext http, TransactionService svc) =>
            Envelope.Ok(http, await svc.ListHoldsAsync(new HoldListQuery(status, mine ?? false, projectId, page ?? 1, pageSize ?? 20), http.RequestAborted)));
        g.MapGet("/holds/{id:long}", async (long id, HttpContext http, TransactionService svc) =>
            Envelope.Ok(http, await svc.GetHoldAsync(id, http.RequestAborted)));
        g.MapPost("/holds", async (HoldRequest body, HttpContext http, TransactionService svc) =>
        {
            var h = await svc.PlaceHoldAsync(body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/sal/holds/{h.Id}", h);
        }).RequireIdempotencyKey().RequiresModuleEnabled("sales");
        g.MapPost("/holds/{id:long}/release", async (long id, HoldActionRequest body, HttpContext http, TransactionService svc) =>
            Envelope.Ok(http, await svc.ReleaseHoldAsync(id, body, http.RequestAborted)));
        g.MapPost("/holds/{id:long}/extend", async (long id, HoldActionRequest body, HttpContext http, TransactionService svc) =>
            Envelope.Ok(http, await svc.ExtendHoldAsync(id, body, http.RequestAborted)));

        // ADR-116: sales funnel / conversion report and per-salesperson figures (sal.report.view).
        g.MapGet("/reports/funnel", async (long? projectId, DateOnly? from, DateOnly? to, HttpContext http, SalesFunnelService svc) =>
            Envelope.Ok(http, await svc.GetAsync(new SalesFunnelQuery(projectId, from, to), http.RequestAborted)));

        g.MapGet("/transactions", async (long? projectId, long? propertyId, long? customerId, string? status, long? salesUserId, bool? isActive, bool? mine,
                string? search, int? page, int? pageSize, HttpContext http, TransactionService svc) =>
            Envelope.Ok(http, await svc.ListAsync(new TransactionListQuery(projectId, propertyId, customerId, status, salesUserId, isActive, mine ?? false,
                search, page ?? 1, pageSize ?? 20), http.RequestAborted)));
        g.MapGet("/transactions/{id:long}", async (long id, HttpContext http, TransactionService svc) =>
            Envelope.Ok(http, await svc.GetAsync(id, http.RequestAborted)));
        g.MapGet("/transactions/{id:long}/timeline", async (long id, HttpContext http, TransactionService svc) =>
            Envelope.Ok(http, await svc.TimelineAsync(id, http.RequestAborted)));
        g.MapPut("/transactions/{id:long}/parties", async (long id, PartiesRequest body, HttpContext http, TransactionService svc) =>
            Envelope.Ok(http, await svc.SetPartiesAsync(id, body, http.RequestAborted)));

        g.MapPost("/quotations/calculate", async (QuotationInput body, HttpContext http, QuotationService svc) =>
            Envelope.Ok(http, await svc.CalculateAsync(body, http.RequestAborted)));
        g.MapGet("/quotations", async (long? transactionId, long? propertyId, string? status, int? page, int? pageSize, HttpContext http, QuotationService svc) =>
            Envelope.Ok(http, await svc.ListAsync(new QuotationListQuery(transactionId, propertyId, status, page ?? 1, pageSize ?? 20), http.RequestAborted)));
        g.MapGet("/quotations/{id:long}", async (long id, HttpContext http, QuotationService svc) =>
            Envelope.Ok(http, await svc.GetAsync(id, http.RequestAborted)));
        g.MapPost("/quotations", async (QuotationInput body, HttpContext http, QuotationService svc) =>
        {
            var q = await svc.CreateAsync(body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/sal/quotations/{q.Id}", q);
        }).RequireIdempotencyKey().RequiresModuleEnabled("sales");
        g.MapPost("/quotations/{id:long}/issue", async (long id, QuotationActionRequest body, HttpContext http, QuotationService svc) =>
            Envelope.Ok(http, await svc.IssueAsync(id, body, http.RequestAborted)));
        g.MapPost("/quotations/{id:long}/accept", async (long id, QuotationAcceptRequest body, HttpContext http, QuotationService svc) =>
            Envelope.Ok(http, await svc.AcceptAsync(id, body, http.RequestAborted)));
        g.MapPost("/quotations/{id:long}/cancel", async (long id, QuotationActionRequest body, HttpContext http, QuotationService svc) =>
            Envelope.Ok(http, await svc.CancelAsync(id, body, http.RequestAborted)));

        // Promotions (ADR-083): read-only simulator and quota usage.
        g.MapPost("/promotions/simulate", async (PromotionSimulationRequest body, HttpContext http, PromotionService svc) =>
            Envelope.Ok(http, await svc.SimulateAsync(body, http.RequestAborted)));
        g.MapGet("/promotions/usage", async (long projectId, DateOnly? from, DateOnly? to, HttpContext http, PromotionService svc) =>
            Envelope.Ok(http, await svc.UsageAsync(projectId, from, to, http.RequestAborted)));

        g.MapGet("/deposits", async (long? transactionId, string? status, int? page, int? pageSize, HttpContext http, DepositService svc) =>
            Envelope.Ok(http, await svc.ListAsync(new DepositListQuery(transactionId, status, page ?? 1, pageSize ?? 20), http.RequestAborted)));
        g.MapGet("/deposits/{id:long}", async (long id, HttpContext http, DepositService svc) =>
            Envelope.Ok(http, await svc.GetAsync(id, http.RequestAborted)));
        g.MapPost("/deposits", async (DepositRequest body, HttpContext http, DepositService svc) =>
        {
            var d = await svc.CreateAsync(body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/sal/deposits/{d.Id}", d);
        }).RequireIdempotencyKey().RequiresModuleEnabled("sales");
        // LD-060 gap G-C: direct deposit offer on an AVAILABLE unit when SAL_SALES_FLOW.skipHold (zero-duration hold written in the same transaction).
        g.MapPost("/deposits/direct", async (DirectDepositRequest body, HttpContext http, DepositService svc) =>
        {
            var d = await svc.CreateDirectAsync(body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/sal/deposits/{d.Id}", d);
        }).RequireIdempotencyKey().RequiresModuleEnabled("sales");

        g.MapGet("/cancellations", async (long? transactionId, string? status, int? page, int? pageSize, HttpContext http, CancellationService svc) =>
            Envelope.Ok(http, await svc.ListAsync(new CancellationListQuery(transactionId, status, page ?? 1, pageSize ?? 20), http.RequestAborted)));
        g.MapGet("/cancellations/{id:long}", async (long id, HttpContext http, CancellationService svc) =>
            Envelope.Ok(http, await svc.GetAsync(id, http.RequestAborted)));
        g.MapPost("/cancellations", async (CancellationRequest body, HttpContext http, CancellationService svc) =>
        {
            var c = await svc.CreateAsync(body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/sal/cancellations/{c.Id}", c);
        }).RequireIdempotencyKey();
        g.MapPost("/cancellations/{id:long}/submit", async (long id, CancellationActionRequest body, HttpContext http, CancellationService svc) =>
            Envelope.Ok(http, await svc.SubmitAsync(id, body, http.RequestAborted)));
        g.MapPost("/cancellations/{id:long}/discard", async (long id, CancellationActionRequest body, HttpContext http, CancellationService svc) =>
            Envelope.Ok(http, await svc.DiscardAsync(id, body, http.RequestAborted)));

        g.MapGet("/swaps", async (long? transactionId, string? status, int? page, int? pageSize, HttpContext http, SwapService svc) =>
            Envelope.Ok(http, await svc.ListAsync(new SwapListQuery(transactionId, status, page ?? 1, pageSize ?? 20), http.RequestAborted)));
        g.MapGet("/swaps/{id:long}", async (long id, HttpContext http, SwapService svc) =>
            Envelope.Ok(http, await svc.GetAsync(id, http.RequestAborted)));
        g.MapPost("/swaps", async (SwapRequest body, HttpContext http, SwapService svc) =>
        {
            var w = await svc.CreateAsync(body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/sal/swaps/{w.Id}", w);
        }).RequireIdempotencyKey();
        g.MapPost("/swaps/{id:long}/submit", async (long id, SwapActionRequest body, HttpContext http, SwapService svc) =>
            Envelope.Ok(http, await svc.SubmitAsync(id, body, http.RequestAborted)));
        g.MapPost("/swaps/{id:long}/discard", async (long id, SwapActionRequest body, HttpContext http, SwapService svc) =>
            Envelope.Ok(http, await svc.DiscardAsync(id, body, http.RequestAborted)));
    }
}
