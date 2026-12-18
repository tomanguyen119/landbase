namespace LandBase.Modules.CustomerService.Contracts;

/// <summary>Permissions of M13 slice 1 (05 §7 cs.*; ADR-027). The customer portal (cs.portal.*) comes with the portal.</summary>
public static class CustomerServicePermissions
{
    public const string TicketView = "cs.ticket.view";
    /// <summary>Record a customer request / complaint received by phone, e-mail, Zalo or at the counter.</summary>
    public const string TicketCreate = "cs.ticket.create";
    /// <summary>Assign, work on, answer, resolve, reopen, close (with the customer's confirmation) and cancel tickets.</summary>
    public const string TicketManage = "cs.ticket.manage";
}

public static class CustomerServiceRules
{
    /// <summary>First-response and resolution hours per priority (legal entity / project scope); not configured → no deadline.</summary>
    public const string TicketSla = "CS_TICKET_SLA";
}
