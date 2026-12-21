using LandBase.Modules.Accounting;

namespace LandBase.Api;

/// <summary>/api/v1/gl – chart of accounts, periods, manual journal entries (two-person posting), trial balance (ADR-030).</summary>
internal static class AccountingEndpoints
{
    public static void Map(WebApplication app)
    {
        var gl = app.MapGroup("/api/v1/gl");

        gl.MapGet("/accounts", async (long? legalEntityId, string? q, bool? postingOnly, HttpContext http, LedgerService svc) =>
            Envelope.Ok(http, await svc.AccountsAsync(legalEntityId, q, postingOnly ?? false, http.RequestAborted)));
        gl.MapPost("/accounts", async (AccountRequest body, HttpContext http, LedgerService svc) =>
        {
            var r = await svc.CreateAccountAsync(body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/gl/accounts/{r.Id}", r);
        });
        gl.MapPut("/accounts/{id:long}", async (long id, AccountRequest body, HttpContext http, LedgerService svc) =>
            Envelope.Ok(http, await svc.UpdateAccountAsync(id, body, http.RequestAborted)));

        gl.MapGet("/periods", async (long? legalEntityId, HttpContext http, LedgerService svc) =>
            Envelope.Ok(http, await svc.PeriodsAsync(legalEntityId, http.RequestAborted)));
        gl.MapPost("/periods", async (PeriodRequest body, HttpContext http, LedgerService svc) =>
        {
            var r = await svc.CreatePeriodAsync(body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/gl/periods/{r.Id}", r);
        });
        gl.MapPost("/periods/{id:long}/lock", async (long id, JournalActionRequest body, HttpContext http, LedgerService svc) =>
            Envelope.Ok(http, await svc.LockPeriodAsync(id, body, http.RequestAborted)));

        gl.MapGet("/entries", async (long? legalEntityId, string? status, string? periodCode, long? accountId, string? q, int? page, int? pageSize,
                HttpContext http, LedgerService svc) =>
            Envelope.Ok(http, await svc.ListEntriesAsync(new JournalListQuery(legalEntityId, status, periodCode, accountId, q, page ?? 1, pageSize ?? 50),
                http.RequestAborted)));
        gl.MapGet("/entries/{id:long}", async (long id, HttpContext http, LedgerService svc) => Envelope.Ok(http, await svc.GetEntryAsync(id, http.RequestAborted)));
        gl.MapPost("/entries", async (JournalRequest body, HttpContext http, LedgerService svc) =>
        {
            var r = await svc.CreateEntryAsync(body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/gl/entries/{r.Id}", r);
        }).RequireIdempotencyKey().RequiresModuleEnabled("accounting");
        gl.MapPut("/entries/{id:long}", async (long id, JournalRequest body, HttpContext http, LedgerService svc) =>
            Envelope.Ok(http, await svc.UpdateEntryAsync(id, body, http.RequestAborted)));
        foreach (var (path, act) in new (string, Func<LedgerService, long, JournalActionRequest, CancellationToken, Task<JournalDto>>)[]
                 {
                     ("submit", (s, id, b, ct) => s.SubmitAsync(id, b, ct)), ("return", (s, id, b, ct) => s.ReturnAsync(id, b, ct)),
                     ("post", (s, id, b, ct) => s.PostAsync(id, b, ct)), ("cancel", (s, id, b, ct) => s.CancelAsync(id, b, ct)),
                 })
            gl.MapPost($"/entries/{{id:long}}/{path}", async (long id, JournalActionRequest body, HttpContext http, LedgerService svc) =>
                Envelope.Ok(http, await act(svc, id, body, http.RequestAborted)));
        gl.MapPost("/entries/{id:long}/reverse", async (long id, JournalRequest body, HttpContext http, LedgerService svc) =>
        {
            var r = await svc.ReverseAsync(id, body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/gl/entries/{r.Id}", r);
        });

        gl.MapGet("/trial-balance", async (long? legalEntityId, DateOnly? from, DateOnly? to, HttpContext http, LedgerService svc) =>
            Envelope.Ok(http, await svc.TrialBalanceAsync(legalEntityId, from, to, http.RequestAborted)));

        // Automatic journal drafts (ADR-041).
        gl.MapGet("/posting-rules", async (long? legalEntityId, HttpContext http, LedgerService svc) =>
            Envelope.Ok(http, await svc.RulesAsync(legalEntityId, http.RequestAborted)));
        gl.MapPost("/posting-rules", async (PostingRuleRequest body, HttpContext http, LedgerService svc) =>
        {
            var r = await svc.CreateRuleAsync(body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/gl/posting-rules/{r.Id}", r);
        });
        gl.MapPost("/posting-rules/{id:long}/deactivate", async (long id, JournalActionRequest body, HttpContext http, LedgerService svc) =>
            Envelope.Ok(http, await svc.DeactivateRuleAsync(id, body, http.RequestAborted)));
        gl.MapPost("/auto-entries", async (AutoEntryRequest body, HttpContext http, LedgerService svc) =>
            Envelope.Ok(http, await svc.PrepareAutoEntriesAsync(body, http.RequestAborted)));
    }
}
