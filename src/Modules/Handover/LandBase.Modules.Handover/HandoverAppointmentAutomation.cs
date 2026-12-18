using System.Globalization;
using LandBase.Modules.Crm.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Modules.Handover;

/// <summary>
/// HANDOVER_APPOINTMENT automation (ADR-066): handovers SCHEDULED or NOTIFIED with an appointment on the target date remind the customer (consent
/// HANDOVER_REMINDER). A reminder is not the formal handover notice and changes no status – only the completion command hands a unit over.
/// One message per handover and appointment time (a new appointment gets a new reminder).
/// </summary>
public sealed class HandoverAppointmentAutomation(IDbSession db, ICustomerDirectory customers, IAutomationSender sender, IClock clock)
    : RepositoryBase(db), IMessageAutomationRunner
{
    public string Code => AutomationCodes.HandoverAppointment;

    private sealed record Row(long Id, long CustomerId, long LegalEntityId, DateTime AppointmentAt, string? AppointmentLocation);

    public async Task<AutomationRunResult> RunAsync(AutomationSettings s, CancellationToken ct = default)
    {
        // AppointmentAt is UTC; the target date is a Vietnam business date.
        var from = s.TargetDate.ToDateTime(TimeOnly.MinValue).AddHours(-7);
        var rows = await QueryAsync<Row>("""
            SELECT TOP (1000) Id, CustomerId, LegalEntityId, AppointmentAt, AppointmentLocation
            FROM hdo.HandoverItem
            WHERE IsDeleted = 0 AND IsActive = 1 AND Status IN ('SCHEDULED','NOTIFIED') AND AppointmentAt >= @from AND AppointmentAt < DATEADD(DAY, 1, @from)
            ORDER BY Id;
            """, new { from });
        var vi = CultureInfo.GetCultureInfo("vi-VN");
        var outcomes = new List<AutomationOutcome>();
        foreach (var row in rows)
        {
            ct.ThrowIfCancellationRequested();
            var local = row.AppointmentAt.AddHours(7);
            var key = $"hdo:{row.Id}:{local:yyyyMMddHHmm}";
            string? skip = null;
            try { await customers.RequireConsentAsync(row.CustomerId, row.LegalEntityId, ConsentActions.HandoverReminder, clock.BusinessToday, ct: ct); }
            catch (AppException e) { skip = e.Code; }
            var phone = skip is null ? await customers.ContactPhoneAsync(row.CustomerId, row.LegalEntityId, ct) : null;
            var name = (await customers.NamesAsync([row.CustomerId], ct)).GetValueOrDefault(row.CustomerId) ?? "";
            var data = new Dictionary<string, string>
            {
                ["customer_name"] = name, ["appointment_time"] = local.ToString("HH:mm dd/MM/yyyy", vi), ["location"] = row.AppointmentLocation ?? "",
            };
            outcomes.Add(await sender.SendAsync(s, key, phone, data, "hdo.HandoverItem", row.Id, skip, ct));
        }
        return new(outcomes.Count(o => o == AutomationOutcome.Sent), outcomes.Count(o => o == AutomationOutcome.Failed), outcomes.Count(o => o == AutomationOutcome.Skipped));
    }
}
