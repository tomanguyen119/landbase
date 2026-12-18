using System.Globalization;
using LandBase.Modules.Collection.Contracts;
using LandBase.Modules.Crm.Contracts;
using LandBase.Modules.Project.Contracts;
using LandBase.Modules.Sales.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Modules.Collection;

public sealed record ReminderCandidate(long InstallmentId, long TransactionId, string? TransactionNo, string? CustomerName, string InstallmentName,
    DateOnly DueDate, decimal AmountOutstanding, string Status, DateTime? ReminderSentAt);

/// <summary>
/// Channel SMS: <see cref="SmsText"/> with placeholders {customer} {transaction} {installment} {amount} {dueDate} (the filled text must match a brand-name
/// template registered with the carriers). Channel ZALO: an approved ZNS template whose parameters are named customer_name, transaction_no,
/// installment_name, amount, due_date.
/// </summary>
public sealed record SendRemindersRequest(int? DaysAhead, string? Channel, string? SmsText, string? TemplateId, IReadOnlyList<long>? InstallmentIds);
public sealed record ReminderSkip(long InstallmentId, string Reason);
public sealed record SendRemindersResult(int Sent, int Failed, IReadOnlyList<ReminderSkip> Skipped);

/// <summary>
/// Payment-due reminders (ADR-065): open installments due from today to today + N days (or overdue) that were not reminded yet, in the caller's projects.
/// A person starts the send; each customer needs an ACTIVE record with a phone and the consent the tenant's policy requires for PAYMENT_REMINDER.
/// One reminder per installment (ReminderSentAt). Nothing about the debt changes.
/// </summary>
public sealed class PaymentReminderService(IDbSession db, IPermissionChecker permissions, IProjectAccess access, ISalesTransactionDirectory deals,
    ICustomerDirectory customers, IMessageGateway gateway, IClock clock) : RepositoryBase(db)
{
    public const int MaxPerRun = 200;

    public async Task<IReadOnlyList<ReminderCandidate>> CandidatesAsync(int? daysAhead, CancellationToken ct = default)
    {
        permissions.Ensure(CollectionPermissions.ReminderSend);
        var rows = await RowsAsync(daysAhead, null, ct);
        var numbers = await deals.NumbersAsync(rows.Select(r => r.TransactionId).ToList(), ct);
        var infos = new Dictionary<long, SalesTransactionInfo?>();
        foreach (var tx in rows.Select(r => r.TransactionId).Distinct()) infos[tx] = await deals.GetAsync(tx, ct);
        var names = await customers.NamesAsync(infos.Values.Where(i => i is not null).Select(i => i!.PrimaryCustomerId).ToList(), ct);
        return rows.Select(r => new ReminderCandidate(r.Id, r.TransactionId, numbers.GetValueOrDefault(r.TransactionId),
            infos[r.TransactionId] is { } i ? names.GetValueOrDefault(i.PrimaryCustomerId) : null, r.InstallmentName, r.DueDate,
            r.AmountDue - r.AmountPaid - r.AmountWaived, r.Status, r.ReminderSentAt)).ToList();
    }

    public async Task<SendRemindersResult> SendAsync(SendRemindersRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(CollectionPermissions.ReminderSend);
        var channel = Input.OneOf(r.Channel, "channel", [MessageChannels.Sms, MessageChannels.Zalo]);
        if (channel == MessageChannels.Sms && string.IsNullOrWhiteSpace(r.SmsText)) throw ValidationException.For("smsText", "Nhập nội dung mẫu SMS.");
        if (channel == MessageChannels.Zalo && string.IsNullOrWhiteSpace(r.TemplateId)) throw ValidationException.For("templateId", "Nhập mã mẫu ZNS đã duyệt.");
        var rows = (await RowsAsync(r.DaysAhead, r.InstallmentIds, ct)).Where(x => x.ReminderSentAt is null).Take(MaxPerRun).ToList();
        int sent = 0, failed = 0;
        var skipped = new List<ReminderSkip>();
        var today = clock.BusinessToday;
        var vi = CultureInfo.GetCultureInfo("vi-VN");
        foreach (var row in rows)
        {
            var deal = await deals.GetAsync(row.TransactionId, ct);
            if (deal is null || !deal.IsActive) { skipped.Add(new(row.Id, "TRANSACTION_CLOSED")); continue; }
            try { await customers.RequireConsentAsync(deal.PrimaryCustomerId, deal.LegalEntityId, ConsentActions.PaymentReminder, today, ct: ct); }
            catch (AppException e) { skipped.Add(new(row.Id, e.Code)); continue; }
            var phone = await customers.ContactPhoneAsync(deal.PrimaryCustomerId, deal.LegalEntityId, ct);
            if (phone is null) { skipped.Add(new(row.Id, "NO_PHONE")); continue; }
            var name = (await customers.NamesAsync([deal.PrimaryCustomerId], ct)).GetValueOrDefault(deal.PrimaryCustomerId) ?? "";
            var amount = (row.AmountDue - row.AmountPaid - row.AmountWaived).ToString("#,##0", vi);
            var due = row.DueDate.ToString("dd/MM/yyyy", vi);
            var data = new Dictionary<string, string>
            {
                ["customer_name"] = name, ["transaction_no"] = deal.TransactionNo, ["installment_name"] = row.InstallmentName, ["amount"] = amount, ["due_date"] = due,
            };
            var text = channel == MessageChannels.Sms
                ? r.SmsText!.Replace("{customer}", name).Replace("{transaction}", deal.TransactionNo).Replace("{installment}", row.InstallmentName)
                    .Replace("{amount}", amount).Replace("{dueDate}", due)
                : null;
            MessageResult result;
            try
            {
                result = await gateway.SendAsync(new OutboundMessage(channel, phone, text, r.TemplateId?.Trim(), channel == MessageChannels.Zalo ? data : null,
                    "col.Installment", row.Id), ct);
            }
            catch (ValidationException) { skipped.Add(new(row.Id, "INVALID_PHONE_OR_TEXT")); continue; }
            if (result.Sent)
            {
                sent++;
                await ExecAsync("UPDATE col.Installment SET ReminderSentAt = SYSUTCDATETIME() WHERE Id = @Id AND ReminderSentAt IS NULL;", new { row.Id });
            }
            else failed++;
        }
        return new SendRemindersResult(sent, failed, skipped);
    }

    private sealed record Row(long Id, long TransactionId, string InstallmentName, DateOnly DueDate, decimal AmountDue, decimal AmountPaid,
        decimal AmountWaived, string Status, DateTime? ReminderSentAt);

    private async Task<List<Row>> RowsAsync(int? daysAhead, IReadOnlyList<long>? ids, CancellationToken ct)
    {
        var days = daysAhead ?? 7;
        if (days is < 0 or > 60) throw ValidationException.For("daysAhead", "Từ 0 đến 60 ngày.");
        var scope = await access.ForPermissionAsync(CollectionPermissions.ReminderSend, ct);
        var today = clock.BusinessToday;
        return (await QueryAsync<Row>("""
            SELECT TOP (500) i.Id, i.TransactionId, i.InstallmentName, i.DueDate, i.AmountDue, i.AmountPaid, i.AmountWaived, i.Status, i.ReminderSentAt
            FROM col.Installment i JOIN col.PaymentSchedule s ON s.Id = i.ScheduleId
            WHERE i.IsDeleted = 0 AND s.IsDeleted = 0 AND s.IsCurrent = 1 AND s.Status = 'ACTIVE'
              AND i.Status IN ('NOT_DUE','DUE','PARTIALLY_PAID','OVERDUE') AND i.DueDate IS NOT NULL AND i.DueDate <= @until
              AND i.AmountDue - i.AmountPaid - i.AmountWaived > 0
              AND (@all = 1 OR i.ProjectId IN @projectIds) AND (@noIds = 1 OR i.Id IN @ids)
            ORDER BY i.DueDate, i.Id;
            """, new
            {
                until = today.AddDays(days), all = scope.All, projectIds = scope.ProjectIds.DefaultIfEmpty(-1).ToArray(),
                noIds = ids is null || ids.Count == 0, ids = (ids ?? []).DefaultIfEmpty(-1).ToArray(),
            })).ToList();
    }
}
