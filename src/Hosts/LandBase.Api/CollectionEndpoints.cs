using LandBase.Modules.Collection;

namespace LandBase.Api;

/// <summary>/api/v1/pay – receipts; /api/v1/col – payment schedules (06 §3.12, ADR-019).</summary>
internal static class CollectionEndpoints
{
    public static void Map(WebApplication app)
    {
        var pay = app.MapGroup("/api/v1/pay");
        pay.MapGet("/receipts", async (long? transactionId, string? status, int? page, int? pageSize, HttpContext http, ReceiptService svc) =>
            Envelope.Ok(http, await svc.ListAsync(new ReceiptListQuery(transactionId, status, page ?? 1, pageSize ?? 20), http.RequestAborted)));
        pay.MapGet("/receipts/{id:long}", async (long id, HttpContext http, ReceiptService svc) =>
            Envelope.Ok(http, await svc.GetAsync(id, http.RequestAborted)));
        pay.MapPost("/receipts", async (ReceiptRequest body, HttpContext http, ReceiptService svc) =>
        {
            var r = await svc.CreateAsync(body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/pay/receipts/{r.Id}", r);
        });
        pay.MapPost("/receipts/{id:long}/confirm", async (long id, HttpContext http, ReceiptService svc) =>
            Envelope.Ok(http, await svc.ConfirmAsync(id, http.RequestAborted)));
        pay.MapPost("/receipts/{id:long}/cancel", async (long id, ReceiptActionRequest body, HttpContext http, ReceiptService svc) =>
            Envelope.Ok(http, await svc.CancelAsync(id, body, http.RequestAborted)));

        var col = app.MapGroup("/api/v1/col");
        col.MapGet("/schedules", async (long transactionId, HttpContext http, PaymentScheduleService svc) =>
            Envelope.Ok(http, await svc.ForTransactionAsync(transactionId, http.RequestAborted)));
    }
}
