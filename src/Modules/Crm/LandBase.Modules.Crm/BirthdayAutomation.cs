using LandBase.Modules.Crm.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Modules.Crm;

/// <summary>
/// BIRTHDAY automation (ADR-066): ACTIVE individual customers whose birthday (day / month, decrypted here only) is the target date, who consented to
/// BIRTHDAY_GREETING for the legal entity they are linked to. One greeting per customer and year; 29/02 birthdays are greeted on 28/02 in other years.
/// </summary>
public sealed class BirthdayAutomation(IDbSession db, ICustomerDirectory customers, IPiiProtector pii, IAutomationSender sender, IClock clock)
    : RepositoryBase(db), IMessageAutomationRunner
{
    public string Code => AutomationCodes.Birthday;

    private sealed record Row(long Id, string FullName, byte[] DateOfBirthEnc, long LegalEntityId);

    public async Task<AutomationRunResult> RunAsync(AutomationSettings s, CancellationToken ct = default)
    {
        var rows = await QueryAsync<Row>("""
            SELECT c.Id, c.FullName, c.DateOfBirthEnc,
                   (SELECT MIN(l.LegalEntityId) FROM crm.CustomerEntityLink l WHERE l.CustomerId = c.Id) AS LegalEntityId
            FROM crm.Customer c
            WHERE c.IsDeleted = 0 AND c.Status = 'ACTIVE' AND c.CustomerType = 'INDIVIDUAL' AND c.DateOfBirthEnc IS NOT NULL
              AND EXISTS (SELECT 1 FROM crm.CustomerEntityLink l WHERE l.CustomerId = c.Id);
            """);
        var target = s.TargetDate;
        var outcomes = new List<AutomationOutcome>();
        foreach (var row in rows)
        {
            ct.ThrowIfCancellationRequested();
            DateOnly dob;
            try { dob = PiiValues.DecryptDateOfBirth(pii, row.DateOfBirthEnc); }
            catch (Exception) { continue; }
            var day = dob is { Month: 2, Day: 29 } && !DateTime.IsLeapYear(target.Year) ? 28 : dob.Day;
            if (dob.Month != target.Month || day != target.Day) continue;
            var key = $"cust:{row.Id}:{target.Year}";
            string? skip = null;
            try { await customers.RequireConsentAsync(row.Id, row.LegalEntityId, ConsentActions.BirthdayGreeting, clock.BusinessToday, ct: ct); }
            catch (AppException e) { skip = e.Code; }
            var phone = skip is null ? await customers.ContactPhoneAsync(row.Id, row.LegalEntityId, ct) : null;
            var data = new Dictionary<string, string> { ["customer_name"] = row.FullName, ["birthday"] = target.ToString("dd/MM") };
            outcomes.Add(await sender.SendAsync(s, key, phone, data, "crm.Customer", row.Id, skip, ct));
        }
        return new(outcomes.Count(o => o == AutomationOutcome.Sent), outcomes.Count(o => o == AutomationOutcome.Failed), outcomes.Count(o => o == AutomationOutcome.Skipped));
    }
}
