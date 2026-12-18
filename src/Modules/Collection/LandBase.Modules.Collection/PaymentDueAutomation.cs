using System.Globalization;
using LandBase.Modules.Crm.Contracts;
using LandBase.Modules.Sales.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Modules.Collection;

/// <summary>
/// PAYMENT_DUE automation (ADR-066): installments of active schedules due on the target date (today + DaysBefore) with money still owed, of active
/// deals, for customers who consented to PAYMENT_REMINDER. One message per installment and due date; ReminderSentAt is set. No debt changes.
/// </summary>
public sealed class PaymentDueAutomation(IDbSession db, ISalesTransactionDirectory deals, ICustomerDirectory customers, IAutomationSender sender,
    IClock clock) : RepositoryBase(db), IMessageAutomationRunner
{
    public string Code => AutomationCodes.PaymentDue;

    private sealed record Row(long Id, long TransactionId, string InstallmentName, DateOnly DueDate, decimal Outstanding);

    public async Task<AutomationRunResult> RunAsync(AutomationSettings s, CancellationToken ct = default)
    {
        var rows = await QueryAsync<Row>("""
            SELECT TOP (1000) i.Id, i.TransactionId, i.InstallmentName, i.DueDate, i.AmountDue - i.AmountPaid - i.AmountWaived AS Outstanding
            FROM col.Installment i JOIN col.PaymentSchedule p ON p.Id = i.ScheduleId
            WHERE i.IsDeleted = 0 AND p.IsDeleted = 0 AND p.IsCurrent = 1 AND p.Status = 'ACTIVE'
              AND i.Status IN ('NOT_DUE','DUE','PARTIALLY_PAID') AND i.DueDate = @TargetDate AND i.AmountDue - i.AmountPaid - i.AmountWaived > 0
            ORDER BY i.Id;
            """, new { s.TargetDate });
        var vi = CultureInfo.GetCultureInfo("vi-VN");
        var outcomes = new List<AutomationOutcome>();
        foreach (var row in rows)
        {
            ct.ThrowIfCancellationRequested();
            var key = $"inst:{row.Id}:{row.DueDate:yyyyMMdd}";
            var deal = await deals.GetAsync(row.TransactionId, ct);
            if (deal is null || !deal.IsActive)
            {
                outcomes.Add(await sender.SendAsync(s, key, null, new Dictionary<string, string>(), "col.Installment", row.Id, "TRANSACTION_CLOSED", ct));
                continue;
            }
            string? skip = null;
            try { await customers.RequireConsentAsync(deal.PrimaryCustomerId, deal.LegalEntityId, ConsentActions.PaymentReminder, clock.BusinessToday, ct: ct); }
            catch (AppException e) { skip = e.Code; }
            var phone = skip is null ? await customers.ContactPhoneAsync(deal.PrimaryCustomerId, deal.LegalEntityId, ct) : null;
            var name = (await customers.NamesAsync([deal.PrimaryCustomerId], ct)).GetValueOrDefault(deal.PrimaryCustomerId) ?? "";
            var data = new Dictionary<string, string>
            {
                ["customer_name"] = name, ["transaction_no"] = deal.TransactionNo, ["installment_name"] = row.InstallmentName,
                ["amount"] = row.Outstanding.ToString("#,##0", vi), ["due_date"] = row.DueDate.ToString("dd/MM/yyyy", vi),
            };
            var outcome = await sender.SendAsync(s, key, phone, data, "col.Installment", row.Id, skip, ct);
            if (outcome == AutomationOutcome.Sent)
                await ExecAsync("UPDATE col.Installment SET ReminderSentAt = SYSUTCDATETIME() WHERE Id = @Id AND ReminderSentAt IS NULL;", new { row.Id });
            outcomes.Add(outcome);
        }
        return new(outcomes.Count(o => o == AutomationOutcome.Sent), outcomes.Count(o => o == AutomationOutcome.Failed), outcomes.Count(o => o == AutomationOutcome.Skipped));
    }
}
