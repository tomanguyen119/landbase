using LandBase.Modules.Agency.Contracts;
using LandBase.Modules.Collection;
using LandBase.Modules.Crm.Contracts;
using LandBase.Modules.CustomerService;
using LandBase.Modules.Handover;
using LandBase.Modules.Sales;
using LandBase.Platform.Identity;
using LandBase.SharedKernel;

namespace LandBase.Api;

/// <summary>
/// External portals (ADR-043). /api/v1/core/portal-users – staff open a portal account for a customer or an agency partner known to the chosen
/// legal entities. /api/v1/customer – the customer portal (CUSTOMER users only, by the UserType gate); every query is filtered by the customer
/// on the signed-in user's own record.
/// </summary>
internal static class PortalEndpoints
{
    public static void Map(WebApplication app)
    {
        app.MapPost("/api/v1/core/portal-users", async (CreatePortalUserRequest body, HttpContext http, UserAdministration users, ICustomerDirectory customers,
            IAgencyDirectory agencies) =>
        {
            var les = (body.LegalEntityIds ?? []).Distinct().ToList();
            if (string.Equals(body.UserType, "CUSTOMER", StringComparison.OrdinalIgnoreCase) && body.CustomerId is { } customerId)
                foreach (var le in les)
                    if (await customers.GetAsync(customerId, le, http.RequestAborted) is null)
                        throw ValidationException.For("legalEntityIds", "Khách hàng chưa liên kết với một trong các pháp nhân đã chọn.");
            if (string.Equals(body.UserType, "AGENCY", StringComparison.OrdinalIgnoreCase) && body.PartnerId is { } partnerId
                && await agencies.PartnerStatusAsync(partnerId, http.RequestAborted) != "ACTIVE")
                throw ValidationException.For("partnerId", "Đối tác đại lý không tồn tại hoặc chưa hoạt động.");
            var id = await users.CreatePortalUserAsync(body with { LegalEntityIds = les }, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/core/users/{id}", new { id });
        });

        var c = app.MapGroup("/api/v1/customer/me");
        c.MapGet("/transactions", async (HttpContext http, CustomerPortalSales s) => Envelope.Ok(http, await s.TransactionsAsync(http.RequestAborted)));
        c.MapGet("/installments", async (HttpContext http, CustomerPortalCollection s) => Envelope.Ok(http, await s.InstallmentsAsync(http.RequestAborted)));
        c.MapGet("/receipts", async (HttpContext http, CustomerPortalCollection s) => Envelope.Ok(http, await s.ReceiptsAsync(http.RequestAborted)));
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
    }
}
