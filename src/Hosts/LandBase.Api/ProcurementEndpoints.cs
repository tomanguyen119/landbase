using LandBase.Modules.Procurement;

namespace LandBase.Api;

/// <summary>/api/v1/pur – suppliers, purchase requests (workflow), purchase orders (two-person issue), goods receipts (ADR-031).</summary>
internal static class ProcurementEndpoints
{
    public static void Map(WebApplication app)
    {
        var pur = app.MapGroup("/api/v1/pur");

        pur.MapGet("/suppliers", async (string? q, string? status, HttpContext http, SupplierService svc) =>
            Envelope.Ok(http, await svc.ListAsync(q, status, http.RequestAborted)));
        pur.MapGet("/suppliers/{id:long}", async (long id, HttpContext http, SupplierService svc) => Envelope.Ok(http, await svc.GetAsync(id, http.RequestAborted)));
        // ADR-096 (BQ-181): supplier bank details – request, then another person approves (not the requester, not a portal account creator).
        pur.MapGet("/suppliers/{id:long}/bank-changes", async (long id, HttpContext http, SupplierBankChangeService svc) =>
            Envelope.Ok(http, await svc.ListAsync(id, http.RequestAborted)));
        pur.MapPost("/suppliers/{id:long}/bank-changes", async (long id, SupplierBankChangeRequest body, HttpContext http, SupplierBankChangeService svc) =>
        {
            var r = await svc.RequestAsync(id, body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/pur/suppliers/{id}/bank-changes", r);
        });
        pur.MapPost("/supplier-bank-changes/{id:long}/approve", async (long id, HttpContext http, SupplierBankChangeService svc) =>
            Envelope.Ok(http, await svc.ApproveAsync(id, http.RequestAborted)));
        pur.MapPost("/supplier-bank-changes/{id:long}/reject", async (long id, SupplierBankReviewRequest body, HttpContext http, SupplierBankChangeService svc) =>
            Envelope.Ok(http, await svc.RejectAsync(id, body, http.RequestAborted)));
        pur.MapPost("/suppliers", async (SupplierRequest body, HttpContext http, SupplierService svc) =>
        {
            var r = await svc.CreateAsync(body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/pur/suppliers/{r.Id}", r);
        }).RequiresModuleEnabled("procurement");
        pur.MapPut("/suppliers/{id:long}", async (long id, SupplierRequest body, HttpContext http, SupplierService svc) =>
            Envelope.Ok(http, await svc.UpdateAsync(id, body, http.RequestAborted)));
        pur.MapPost("/suppliers/{id:long}/block", async (long id, SupplierStatusRequest body, HttpContext http, SupplierService svc) =>
            Envelope.Ok(http, await svc.BlockAsync(id, body, http.RequestAborted)));
        pur.MapPost("/suppliers/{id:long}/unblock", async (long id, SupplierStatusRequest body, HttpContext http, SupplierService svc) =>
            Envelope.Ok(http, await svc.UnblockAsync(id, body, http.RequestAborted)));

        pur.MapGet("/requests", async (long? projectId, string? status, string? q, int? page, int? pageSize, HttpContext http, PurchaseService svc) =>
            Envelope.Ok(http, await svc.ListRequestsAsync(projectId, status, q, page ?? 1, pageSize ?? 50, http.RequestAborted)));
        pur.MapGet("/requests/{id:long}", async (long id, HttpContext http, PurchaseService svc) => Envelope.Ok(http, await svc.GetRequestAsync(id, http.RequestAborted)));
        pur.MapPost("/requests", async (PurchaseRequestInput body, HttpContext http, PurchaseService svc) =>
        {
            var r = await svc.CreateRequestAsync(body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/pur/requests/{r.Id}", r);
        }).RequiresModuleEnabled("procurement");
        pur.MapPut("/requests/{id:long}", async (long id, PurchaseRequestInput body, HttpContext http, PurchaseService svc) =>
            Envelope.Ok(http, await svc.UpdateRequestAsync(id, body, http.RequestAborted)));
        foreach (var (path, act) in new (string, Func<PurchaseService, long, PurchaseActionRequest, CancellationToken, Task<PurchaseRequestDto>>)[]
                 {
                     ("submit", (s, id, b, ct) => s.SubmitRequestAsync(id, b, ct)), ("cancel", (s, id, b, ct) => s.CancelRequestAsync(id, b, ct)),
                     ("close", (s, id, b, ct) => s.CloseRequestAsync(id, b, ct)),
                 })
            pur.MapPost($"/requests/{{id:long}}/{path}", async (long id, PurchaseActionRequest body, HttpContext http, PurchaseService svc) =>
                Envelope.Ok(http, await act(svc, id, body, http.RequestAborted)));

        pur.MapGet("/orders", async (long? projectId, long? requestId, string? status, string? q, int? page, int? pageSize, HttpContext http, PurchaseService svc) =>
            Envelope.Ok(http, await svc.ListOrdersAsync(projectId, requestId, status, q, page ?? 1, pageSize ?? 50, http.RequestAborted)));
        pur.MapGet("/orders/{id:long}", async (long id, HttpContext http, PurchaseService svc) => Envelope.Ok(http, await svc.GetOrderAsync(id, http.RequestAborted)));
        pur.MapPost("/orders", async (OrderInput body, HttpContext http, PurchaseService svc) =>
        {
            var r = await svc.CreateOrderAsync(body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/pur/orders/{r.Id}", r);
        }).RequiresModuleEnabled("procurement");
        pur.MapPut("/orders/{id:long}", async (long id, OrderInput body, HttpContext http, PurchaseService svc) =>
            Envelope.Ok(http, await svc.UpdateOrderAsync(id, body, http.RequestAborted)));
        foreach (var (path, act) in new (string, Func<PurchaseService, long, PurchaseActionRequest, CancellationToken, Task<OrderDto>>)[]
                 {
                     ("issue", (s, id, b, ct) => s.IssueOrderAsync(id, b, ct)), ("cancel", (s, id, b, ct) => s.CancelOrderAsync(id, b, ct)),
                     ("close", (s, id, b, ct) => s.CloseOrderAsync(id, b, ct)),
                 })
            pur.MapPost($"/orders/{{id:long}}/{path}", async (long id, PurchaseActionRequest body, HttpContext http, PurchaseService svc) =>
                Envelope.Ok(http, await act(svc, id, body, http.RequestAborted)));
        pur.MapPost("/orders/{id:long}/receipts", async (long id, ReceiptInput body, HttpContext http, PurchaseService svc) =>
            Envelope.Ok(http, await svc.ReceiveAsync(id, body, http.RequestAborted))).RequireIdempotencyKey();

        // Vendor portal, internal side (ADR-075): the supplier's response and invoices on an order; invoice review (no posting, no payment).
        pur.MapGet("/orders/{id:long}/vendor-activity", async (long id, HttpContext http, SupplierInvoiceService svc) =>
            Envelope.Ok(http, await svc.ForOrderAsync(id, http.RequestAborted)));
        pur.MapPost("/supplier-invoices/{id:long}/accept", async (long id, PurchaseActionRequest body, HttpContext http, SupplierInvoiceService svc) =>
            Envelope.Ok(http, await svc.AcceptAsync(id, body, http.RequestAborted)));
        pur.MapPost("/supplier-invoices/{id:long}/reject", async (long id, PurchaseActionRequest body, HttpContext http, SupplierInvoiceService svc) =>
            Envelope.Ok(http, await svc.RejectAsync(id, body, http.RequestAborted)));

        // Payables (ADR-097): supplier / contractor invoices recorded by staff (against an order or a contract), 3-way match shown on each invoice.
        pur.MapGet("/supplier-invoices", async (string? status, long? supplierId, string? q, HttpContext http, PayablesService svc) =>
            Envelope.Ok(http, await svc.ListAsync(status, supplierId, q, http.RequestAborted)));
        pur.MapGet("/supplier-invoices/{id:long}", async (long id, HttpContext http, PayablesService svc) =>
            Envelope.Ok(http, await svc.GetAsync(id, http.RequestAborted)));
        pur.MapPost("/supplier-invoices", async (InternalInvoiceInput body, HttpContext http, PayablesService svc) =>
        {
            var r = await svc.RecordAsync(body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/pur/supplier-invoices/{r.Id}", r);
        }).RequireIdempotencyKey();
    }
}
