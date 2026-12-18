using LandBase.Modules.Agency;
using LandBase.Modules.Agency.Contracts;
using LandBase.Modules.Collection;
using LandBase.Modules.Crm.Contracts;
using LandBase.Modules.CustomerService;
using LandBase.Modules.Handover;
using LandBase.Modules.Procurement;
using LandBase.Modules.Procurement.Contracts;
using LandBase.Modules.Sales;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Identity;
using LandBase.SharedKernel;

namespace LandBase.Api;

/// <summary>
/// External portals (ADR-043). /api/v1/core/portal-users – staff open a portal account for a customer or an agency partner known to the chosen
/// legal entities. /api/v1/customer – the customer portal (CUSTOMER users only, by the UserType gate); every query is filtered by the customer
/// on the signed-in user's own record. /api/v1/agency – the agency portal (ADR-044), by the partner on the account.
/// </summary>
internal static class PortalEndpoints
{
    public static void Map(WebApplication app)
    {
        // ADR-096 (BQ-181): periodic review of portal accounts (creator, last sign-in) – core.user.view.
        app.MapGet("/api/v1/core/portal-users/review", async (string? userType, HttpContext http, UserAdministration users) =>
            Envelope.Ok(http, await users.PortalAccountReviewAsync(userType, http.RequestAborted)));
        app.MapPost("/api/v1/core/portal-users", async (CreatePortalUserRequest body, HttpContext http, UserAdministration users, ICustomerDirectory customers,
            IAgencyDirectory agencies, ISupplierDirectory suppliers, ICurrentUser me, IServiceScopeFactory scopes) =>
        {
            var les = (body.LegalEntityIds ?? []).Distinct().ToList();
            if (string.Equals(body.UserType, "CUSTOMER", StringComparison.OrdinalIgnoreCase) && body.CustomerId is { } customerId)
                foreach (var le in les)
                    if (await customers.GetAsync(customerId, le, http.RequestAborted) is null)
                        throw ValidationException.For("legalEntityIds", "Khách hàng chưa liên kết với một trong các pháp nhân đã chọn.");
            if (string.Equals(body.UserType, "AGENCY", StringComparison.OrdinalIgnoreCase) && body.PartnerId is { } partnerId
                && await agencies.PartnerStatusAsync(partnerId, http.RequestAborted) != "ACTIVE")
                throw ValidationException.For("partnerId", "Đối tác đại lý không tồn tại hoặc chưa hoạt động.");
            if (string.Equals(body.UserType, "VENDOR", StringComparison.OrdinalIgnoreCase) && body.PartnerId is { } supplierId)
            {
                if (les.Count != 1) throw ValidationException.For("legalEntityIds", "Tài khoản nhà cung cấp chỉ gắn với pháp nhân của nhà cung cấp đó.");
                var s = await SupplierInLegalEntityAsync(les[0], supplierId, suppliers, me, scopes, http);
                if (s is null || s.Status != "ACTIVE") throw ValidationException.For("partnerId", "Nhà cung cấp không tồn tại hoặc đang bị chặn.");
                if (les[0] != s.LegalEntityId)
                    throw ValidationException.For("legalEntityIds", "Tài khoản nhà cung cấp chỉ gắn với pháp nhân của nhà cung cấp đó.");
            }
            var id = await users.CreatePortalUserAsync(body with { LegalEntityIds = les }, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/core/users/{id}", new { id });
        });

        var c = app.MapGroup("/api/v1/customer/me");
        c.MapGet("/transactions", async (HttpContext http, CustomerPortalSales s) => Envelope.Ok(http, await s.TransactionsAsync(http.RequestAborted)));
        c.MapGet("/installments", async (HttpContext http, CustomerPortalCollection s) => Envelope.Ok(http, await s.InstallmentsAsync(http.RequestAborted)));
        c.MapGet("/receipts", async (HttpContext http, CustomerPortalCollection s) => Envelope.Ok(http, await s.ReceiptsAsync(http.RequestAborted)));
        // Issued late-payment penalty notices of the customer's deals (ADR-082).
        c.MapGet("/penalty-notices", async (HttpContext http, CustomerPortalCollection s) => Envelope.Ok(http, await s.PenaltyNoticesAsync(http.RequestAborted)));
        c.MapGet("/payment-terms", async (HttpContext http, CustomerPortalCollection s) => Envelope.Ok(http, await s.PaymentTermsAsync(http.RequestAborted)));
        c.MapGet("/handovers", async (HttpContext http, CustomerPortalHandover s) => Envelope.Ok(http, await s.HandoversAsync(http.RequestAborted)));
        c.MapGet("/tickets", async (HttpContext http, TicketService s) => Envelope.Ok(http, await s.PortalListAsync(http.RequestAborted)));
        c.MapGet("/tickets/{id:long}", async (long id, HttpContext http, TicketService s) => Envelope.Ok(http, await s.PortalGetAsync(id, http.RequestAborted)));
        c.MapPost("/tickets", async (PortalTicketRequest body, HttpContext http, TicketService s) =>
        {
            var r = await s.PortalCreateAsync(body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/customer/me/tickets/{r.Id}", r);
        });
        c.MapPost("/tickets/{id:long}/comments", async (long id, PortalCommentRequest body, HttpContext http, TicketService s) =>
            Envelope.Ok(http, await s.PortalCommentAsync(id, body, http.RequestAborted)));

        // Agency portal (ADR-044): AGENCY users only, filtered by the partner on the account.
        var a = app.MapGroup("/api/v1/agency/me");
        a.MapGet("/contracts", async (HttpContext http, AgencyPortal s) => Envelope.Ok(http, await s.ContractsAsync(http.RequestAborted)));
        a.MapGet("/units", async (HttpContext http, AgencyPortal s) => Envelope.Ok(http, await s.UnitsAsync(http.RequestAborted)));
        a.MapGet("/transactions", async (HttpContext http, AgencyPortalSales s) => Envelope.Ok(http, await s.TransactionsAsync(http.RequestAborted)));
        // ADR-076: own commission lines and submitted statements; confirm or dispute.
        a.MapGet("/commission/lines", async (HttpContext http, LandBase.Modules.Agency.Commission.AgencyCommissionPortal s) =>
            Envelope.Ok(http, await s.LinesAsync(http.RequestAborted)));
        a.MapGet("/commission/statements", async (HttpContext http, LandBase.Modules.Agency.Commission.AgencyCommissionPortal s) =>
            Envelope.Ok(http, await s.StatementsAsync(http.RequestAborted)));
        a.MapGet("/commission/statements/{id:long}", async (long id, HttpContext http, LandBase.Modules.Agency.Commission.AgencyCommissionPortal s) =>
            Envelope.Ok(http, await s.StatementAsync(id, http.RequestAborted)));
        a.MapPost("/commission/statements/{id:long}/confirm", async (long id, LandBase.Modules.Agency.Commission.AgencyResponseRequest body, HttpContext http,
            LandBase.Modules.Agency.Commission.AgencyCommissionPortal s) => Envelope.Ok(http, await s.ConfirmAsync(id, body, http.RequestAborted)));
        a.MapPost("/commission/statements/{id:long}/dispute", async (long id, LandBase.Modules.Agency.Commission.AgencyResponseRequest body, HttpContext http,
            LandBase.Modules.Agency.Commission.AgencyCommissionPortal s) => Envelope.Ok(http, await s.DisputeAsync(id, body, http.RequestAborted)));

        // Vendor portal (ADR-046): VENDOR users only, filtered by the supplier on the account.
        var v = app.MapGroup("/api/v1/vendor/me");
        v.MapGet("/orders", async (HttpContext http, VendorPortal s) => Envelope.Ok(http, await s.OrdersAsync(http.RequestAborted)));
        v.MapGet("/orders/{id:long}", async (long id, HttpContext http, VendorPortal s) => Envelope.Ok(http, await s.OrderAsync(id, http.RequestAborted)));
        // ADR-075: answer an issued order once; invoices with a PDF/XML file (declared amounts; no posting, no payable).
        v.MapPost("/orders/{id:long}/confirm", async (long id, VendorConfirmRequest body, HttpContext http, VendorPortal s) =>
            Envelope.Ok(http, await s.ConfirmAsync(id, body, http.RequestAborted)));
        v.MapPost("/orders/{id:long}/decline", async (long id, VendorDeclineRequest body, HttpContext http, VendorPortal s) =>
            Envelope.Ok(http, await s.DeclineAsync(id, body, http.RequestAborted)));
        v.MapGet("/invoices", async (HttpContext http, VendorPortal s) => Envelope.Ok(http, await s.InvoicesAsync(http.RequestAborted)));
        var docOptions = app.Services.GetRequiredService<LandBase.Platform.Documents.DocumentOptions>();
        v.MapPost("/invoices", async (HttpContext http, VendorPortal s) =>
        {
            if (!http.Request.HasFormContentType) throw ValidationException.For("file", "Gửi hóa đơn bằng multipart/form-data.");
            var form = await http.Request.ReadFormAsync(http.RequestAborted);
            if (form.Files.Count > 1 || (form.Files.Count == 1 && form.Files[0].Name != "file"))
                throw ValidationException.For("file", "Gửi đúng một tệp trong trường 'file'.");
            var f = form.Files.Count == 1 ? form.Files[0] : null;
            string? Text(string k) => string.IsNullOrWhiteSpace(form[k]) ? null : form[k].ToString().Trim();
            T? Parse<T>(string k) where T : struct, IParsable<T> =>
                Text(k) is not { } t ? null : T.TryParse(t, System.Globalization.CultureInfo.InvariantCulture, out var x) ? x
                    : throw ValidationException.For(char.ToLowerInvariant(k[0]) + k[1..], "Giá trị không hợp lệ.");
            var input = new VendorInvoiceInput(Parse<long>("orderId"), Text("invoiceNo"), Parse<DateOnly>("invoiceDate"), Parse<decimal>("amountBeforeTax"),
                Parse<decimal>("vatAmount"), Parse<decimal>("totalAmount"), Text("note"));
            var r = await s.SubmitInvoiceAsync(input, f is null ? null : new VendorInvoiceFile(f.FileName, f.Length, f.OpenReadStream()), http.RequestAborted);
            return Envelope.Created(http, "/api/v1/vendor/me/invoices", r);
        }).DisableAntiforgery().WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(docOptions.MaxFileBytes + 1024 * 1024));
    }

    /// <summary>
    /// Suppliers are legal-entity data (RLS). A user administrator links a supplier of its working legal entity; the tenant administrator administers
    /// every legal entity of the tenant without being a member of one, so the supplier is read in a data context of exactly the legal entity of the
    /// request (tenant RLS still applies; never several legal entities, never the system bypass).
    /// </summary>
    private static async Task<SupplierInfo?> SupplierInLegalEntityAsync(long legalEntityId, long supplierId, ISupplierDirectory suppliers, ICurrentUser me,
        IServiceScopeFactory scopes, HttpContext http)
    {
        if (!me.IsTenantAdmin || me.LegalEntityIds.Contains(legalEntityId)) return await suppliers.GetAsync(supplierId, http.RequestAborted);
        await using var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ScopedDataContextAccessor>()
            .Set(DataContext.ForUser(me.TenantId, me.UserId, [legalEntityId], http.TraceIdentifier));
        return await scope.ServiceProvider.GetRequiredService<ISupplierDirectory>().GetAsync(supplierId, http.RequestAborted);
    }
}
