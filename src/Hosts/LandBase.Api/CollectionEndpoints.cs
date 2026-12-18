using LandBase.Modules.Collection;

namespace LandBase.Api;

/// <summary>/api/v1/pay – receipts; /api/v1/col – payment schedules (06 §3.12, ADR-019).</summary>
internal static class CollectionEndpoints
{
    public static void Map(WebApplication app)
    {
        var pay = app.MapGroup("/api/v1/pay");
        pay.MapGet("/receipts", async (long? transactionId, string? status, bool? unallocatedOnly, int? page, int? pageSize, HttpContext http, ReceiptService svc) =>
            Envelope.Ok(http, await svc.ListAsync(new ReceiptListQuery(transactionId, status, unallocatedOnly ?? false, page ?? 1, pageSize ?? 20), http.RequestAborted)));
        pay.MapGet("/receipts/{id:long}", async (long id, HttpContext http, ReceiptService svc) =>
            Envelope.Ok(http, await svc.GetAsync(id, http.RequestAborted)));
        pay.MapPost("/receipts", async (ReceiptRequest body, HttpContext http, ReceiptService svc) =>
        {
            var r = await svc.CreateAsync(body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/pay/receipts/{r.Id}", r);
        }).RequireIdempotencyKey();
        pay.MapPost("/receipts/{id:long}/confirm", async (long id, HttpContext http, ReceiptService svc) =>
            Envelope.Ok(http, await svc.ConfirmAsync(id, http.RequestAborted)));
        pay.MapPost("/receipts/{id:long}/allocations", async (long id, AllocationRequest body, HttpContext http, ReceiptService svc) =>
            Envelope.Ok(http, await svc.AllocateAsync(id, body, http.RequestAborted))).RequireIdempotencyKey();
        pay.MapPost("/allocations/{id:long}/reverse", async (long id, AllocationReverseRequest body, HttpContext http, ReceiptService svc) =>
            Envelope.Ok(http, await svc.ReverseAllocationAsync(id, body, http.RequestAborted))).RequireIdempotencyKey();
        pay.MapPost("/receipts/{id:long}/cancel", async (long id, ReceiptActionRequest body, HttpContext http, ReceiptService svc) =>
            Envelope.Ok(http, await svc.CancelAsync(id, body, http.RequestAborted)));

        var col = app.MapGroup("/api/v1/col");
        // Payment-due reminders by SMS / Zalo (ADR-065): a person reviews the list and sends.
        col.MapGet("/reminders", async (int? daysAhead, HttpContext http, PaymentReminderService svc) =>
            Envelope.Ok(http, await svc.CandidatesAsync(daysAhead, http.RequestAborted)));
        col.MapPost("/reminders/send", async (SendRemindersRequest body, HttpContext http, PaymentReminderService svc) =>
            Envelope.Ok(http, await svc.SendAsync(body, http.RequestAborted)));
        // AI draft of a reminder for one installment (ADR-072): text only, nothing sent; no-store (never kept for idempotent replay).
        col.MapPost("/installments/{id:long}/ai-draft-reminder", async (long id, HttpContext http, ReminderDraftService svc) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            return Envelope.Ok(http, await svc.DraftAsync(id, http.RequestAborted));
        });
        col.MapGet("/schedules", async (long transactionId, HttpContext http, PaymentScheduleService svc) =>
            Envelope.Ok(http, await svc.ForTransactionAsync(transactionId, http.RequestAborted)));
        col.MapGet("/installments", async (long? projectId, string? status, bool? overdueOnly, DateOnly? dueTo, int? page, int? pageSize, HttpContext http,
            InstallmentQueries svc) =>
            Envelope.Ok(http, await svc.ListAsync(new InstallmentListQuery(projectId, status, overdueOnly ?? false, dueTo, page ?? 1, pageSize ?? 50),
                http.RequestAborted)));
    }
}
