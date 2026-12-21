using LandBase.Modules.Accounting.Finance;
using LandBase.Platform.Rules.AdminUnits;
using LandBase.SharedKernel;

namespace LandBase.Api;

/// <summary>
/// /api/v1/fin – payables, payment requests and payments, cash books and bank accounts, bank statements, customer refunds (ADR-097).
/// Every business POST needs an Idempotency-Key. Approvals go through the workflow inbox (PAYMENT_REQUEST, CUSTOMER_REFUND).
/// </summary>
internal static class FinanceEndpoints
{
    public static void Map(WebApplication app)
    {
        var fin = app.MapGroup("/api/v1/fin");

        // Settings: 3-way match tolerance, budget check (FIN_PAYABLES).
        fin.MapGet("/settings", async (HttpContext http, PayablesSettingsService s) => Envelope.Ok(http, await s.GetAsync(http.RequestAborted)));
        fin.MapPut("/settings", async (PayablesSettingsRequest body, HttpContext http, PayablesSettingsService s) =>
            Envelope.Ok(http, await s.SaveAsync(body, http.RequestAborted)));

        // ADR-117 (A06 audit): project finance position – contract value, receivables, money received, accounting revenue, costs – side by side.
        fin.MapGet("/projects/{projectId:long}/position", async (long projectId, DateOnly? asOf, HttpContext http, ProjectFinancePositionService s) =>
            Envelope.Ok(http, await s.GetAsync(projectId, asOf, http.RequestAborted)));

        // Cash books and bank accounts.
        fin.MapGet("/cash-accounts", async (long? legalEntityId, HttpContext http, CashAccountService s) =>
            Envelope.Ok(http, await s.ListAsync(legalEntityId, http.RequestAborted)));
        fin.MapGet("/cash-accounts/{id:long}", async (long id, HttpContext http, CashAccountService s) => Envelope.Ok(http, await s.GetAsync(id, http.RequestAborted)));
        fin.MapPost("/cash-accounts", async (CashAccountRequest body, HttpContext http, CashAccountService s) =>
        {
            var r = await s.CreateAsync(body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/fin/cash-accounts/{r.Id}", r);
        }).RequireIdempotencyKey();
        fin.MapPut("/cash-accounts/{id:long}", async (long id, CashAccountUpdate body, HttpContext http, CashAccountService s) =>
            Envelope.Ok(http, await s.UpdateAsync(id, body, http.RequestAborted)));
        fin.MapGet("/cash-accounts/{id:long}/book", async (long id, DateOnly? from, DateOnly? to, HttpContext http, CashAccountService s) =>
            Envelope.Ok(http, await s.BookAsync(id, from, to, http.RequestAborted)));
        fin.MapGet("/cash-position", async (DateOnly? asOf, HttpContext http, CashAccountService s) =>
            Envelope.Ok(http, await s.PositionAsync(asOf, http.RequestAborted)));

        // Bank statements: import (multipart, field 'file'), suggested matches confirmed by a person.
        fin.MapGet("/statements", async (long? cashAccountId, HttpContext http, StatementService s) =>
            Envelope.Ok(http, await s.ListAsync(cashAccountId, http.RequestAborted)));
        fin.MapGet("/statements/{id:long}", async (long id, HttpContext http, StatementService s) => Envelope.Ok(http, await s.GetAsync(id, http.RequestAborted)));
        fin.MapPost("/cash-accounts/{id:long}/statements", async (long id, HttpContext http, StatementService s) =>
        {
            if (!http.Request.HasFormContentType) throw ValidationException.For("file", "Gửi tệp bằng multipart/form-data.");
            var form = await http.Request.ReadFormAsync(http.RequestAborted);
            if (form.Files.Count != 1 || form.Files[0].Name != "file") throw ValidationException.For("file", "Gửi đúng một tệp trong trường 'file'.");
            var f = form.Files[0];
            if (f.Length > AdminUnitFile.MaxBytes) throw ValidationException.For("file", "Tệp vượt quá 10 MB.");
            using var ms = new MemoryStream();
            await f.CopyToAsync(ms, http.RequestAborted);
            var r = await s.ImportAsync(id, f.FileName, ms.ToArray(), http.RequestAborted);
            return r.Statement is { } st ? Envelope.Created(http, $"/api/v1/fin/statements/{st.Id}", r) : Envelope.Ok(http, r);
        }).RequireIdempotencyKey().DisableAntiforgery()
            .WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(AdminUnitFile.MaxBytes + 1024 * 1024));
        fin.MapGet("/statement-lines/{id:long}/candidates", async (long id, HttpContext http, StatementService s) =>
            Envelope.Ok(http, await s.CandidatesAsync(id, http.RequestAborted)));
        fin.MapPost("/statement-lines/{id:long}/confirm", async (long id, MatchInput body, HttpContext http, StatementService s) =>
            Envelope.Ok(http, await s.ConfirmAsync(id, body, http.RequestAborted))).RequireIdempotencyKey();
        fin.MapPost("/statement-lines/{id:long}/ignore", async (long id, IgnoreInput body, HttpContext http, StatementService s) =>
            Envelope.Ok(http, await s.IgnoreAsync(id, body, http.RequestAborted))).RequireIdempotencyKey();
        fin.MapPost("/statement-lines/{id:long}/unmatch", async (long id, IgnoreInput body, HttpContext http, StatementService s) =>
            Envelope.Ok(http, await s.UnmatchAsync(id, body, http.RequestAborted))).RequireIdempotencyKey();

        // Payables reports.
        fin.MapGet("/payables/open", async (long? legalEntityId, long? supplierId, DateOnly? asOf, HttpContext http, PayablesReportService s) =>
            Envelope.Ok(http, await s.OpenInvoicesAsync(legalEntityId, supplierId, asOf, http.RequestAborted)));
        fin.MapGet("/payables/aging", async (long? legalEntityId, DateOnly? asOf, HttpContext http, PayablesReportService s) =>
            Envelope.Ok(http, await s.AgingAsync(legalEntityId, asOf, http.RequestAborted)));
        fin.MapGet("/payables/suppliers/{id:long}/ledger", async (long id, DateOnly? from, DateOnly? to, HttpContext http, PayablesReportService s) =>
            Envelope.Ok(http, await s.SupplierLedgerAsync(id, from, to, http.RequestAborted)));

        // Payment requests → payments.
        fin.MapGet("/payment-requests", async (string? status, string? payeeType, long? supplierId, string? q, int? page, int? pageSize, HttpContext http,
            PaymentService s) => Envelope.Ok(http, await s.ListAsync(status, payeeType, supplierId, q, page ?? 1, pageSize ?? 50, http.RequestAborted)));
        fin.MapGet("/payment-requests/{id:long}", async (long id, HttpContext http, PaymentService s) => Envelope.Ok(http, await s.GetAsync(id, http.RequestAborted)));
        fin.MapPost("/payment-requests", async (PaymentRequestInput body, HttpContext http, PaymentService s) =>
        {
            var r = await s.CreateAsync(body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/fin/payment-requests/{r.Id}", r);
        }).RequireIdempotencyKey().RequiresModuleEnabled("finance");
        fin.MapPut("/payment-requests/{id:long}", async (long id, PaymentRequestInput body, HttpContext http, PaymentService s) =>
            Envelope.Ok(http, await s.UpdateAsync(id, body, http.RequestAborted)));
        fin.MapPost("/payment-requests/{id:long}/submit", async (long id, PaymentActionRequest body, HttpContext http, PaymentService s) =>
            Envelope.Ok(http, await s.SubmitAsync(id, body, http.RequestAborted))).RequireIdempotencyKey();
        fin.MapPost("/payment-requests/{id:long}/cancel", async (long id, PaymentActionRequest body, HttpContext http, PaymentService s) =>
            Envelope.Ok(http, await s.CancelAsync(id, body, http.RequestAborted))).RequireIdempotencyKey();
        fin.MapPost("/payment-requests/{id:long}/pay", async (long id, PayInput body, HttpContext http, PaymentService s) =>
            Envelope.Ok(http, await s.PayAsync(id, body, http.RequestAborted))).RequireIdempotencyKey();
        fin.MapGet("/payments", async (long? cashAccountId, string? status, DateOnly? from, DateOnly? to, HttpContext http, PaymentService s) =>
            Envelope.Ok(http, await s.ListPaymentsAsync(cashAccountId, status, from, to, http.RequestAborted)));
        fin.MapPost("/payments/{id:long}/reverse", async (long id, ReverseInput body, HttpContext http, PaymentService s) =>
            Envelope.Ok(http, await s.ReverseAsync(id, body, http.RequestAborted))).RequireIdempotencyKey();

        // Customer refunds.
        fin.MapGet("/refunds", async (string? status, long? transactionId, HttpContext http, RefundService s) =>
            Envelope.Ok(http, await s.ListAsync(status, transactionId, http.RequestAborted)));
        fin.MapGet("/refunds/{id:long}", async (long id, HttpContext http, RefundService s) => Envelope.Ok(http, await s.GetAsync(id, http.RequestAborted)));
        fin.MapPost("/refunds", async (RefundInput body, HttpContext http, RefundService s) =>
        {
            var r = await s.CreateAsync(body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/fin/refunds/{r.Id}", r);
        }).RequireIdempotencyKey();
        fin.MapPut("/refunds/{id:long}", async (long id, RefundInput body, HttpContext http, RefundService s) =>
            Envelope.Ok(http, await s.UpdateAsync(id, body, http.RequestAborted)));
        fin.MapPost("/refunds/{id:long}/submit", async (long id, PaymentActionRequest body, HttpContext http, RefundService s) =>
            Envelope.Ok(http, await s.SubmitAsync(id, body, http.RequestAborted))).RequireIdempotencyKey();
        fin.MapPost("/refunds/{id:long}/cancel", async (long id, PaymentActionRequest body, HttpContext http, RefundService s) =>
            Envelope.Ok(http, await s.CancelAsync(id, body, http.RequestAborted))).RequireIdempotencyKey();
    }
}
