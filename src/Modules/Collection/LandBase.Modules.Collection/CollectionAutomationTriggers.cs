using LandBase.Modules.Sales.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;

namespace LandBase.Modules.Collection;

/// <summary>
/// Collection triggers for automation rules (ADR-081): an installment falls due in N days or is overdue by N days (schedule, outstanding amount only,
/// active schedule, active deal) and a receipt was confirmed. Owner = salesperson of the schedule, customer = buyer. No debt is changed.
/// </summary>
internal sealed class CollectionAutomationTriggers(IDbSession db, ISalesTransactionDirectory deals) : RepositoryBase(db), IAutomationTriggerSource
{
    private static List<AutomationField> InstallmentFields() =>
    [
        new("installment_name", "Tên đợt", AutomationFieldTypes.String),
        new("component", "Khoản thu", AutomationFieldTypes.Enum, ["DEPOSIT", "PRINCIPAL", "MAINTENANCE_FEE", "CERTIFICATE_FEE", "LATE_INTEREST", "OTHER"]),
        new("installment_status", "Trạng thái đợt", AutomationFieldTypes.Enum, ["NOT_DUE", "DUE", "PARTIALLY_PAID", "PAID", "OVERDUE", "WAIVED", "CANCELLED"]),
        new("due_date", "Hạn thanh toán", AutomationFieldTypes.Date),
        new("amount_outstanding", "Số còn phải thu", AutomationFieldTypes.Number),
        new("transaction_no", "Số giao dịch", AutomationFieldTypes.String),
        new("project_id", "Dự án", AutomationFieldTypes.Id),
        new("sales_user_id", "Nhân viên kinh doanh", AutomationFieldTypes.Id),
    ];

    public IReadOnlyList<AutomationTrigger> Triggers { get; } =
    [
        new("INSTALLMENT_DUE_SOON", "Đợt thanh toán đến hạn sau N ngày", "COLLECTION", AutomationTrigger.KindSchedule, null, "col.Installment", InstallmentFields(),
            HasCustomer: true, HasOwner: true, CanCreateTask: true, OffsetUnit: "DAYS", OffsetMin: 0, OffsetMax: 60),
        new("INSTALLMENT_OVERDUE", "Đợt thanh toán quá hạn N ngày", "COLLECTION", AutomationTrigger.KindSchedule, null, "col.Installment", InstallmentFields(),
            HasCustomer: true, HasOwner: true, CanCreateTask: true, OffsetUnit: "DAYS", OffsetMin: 1, OffsetMax: 365),
        new("RECEIPT_CONFIRMED", "Phiếu thu đã được xác nhận", "COLLECTION", AutomationTrigger.KindEvent, "Receipt.Confirmed", "pay.ReceiptVoucher",
        [
            new("receipt_no", "Số phiếu thu", AutomationFieldTypes.String),
            new("receipt_channel", "Hình thức thu", AutomationFieldTypes.Enum, ["BANK_TRANSFER", "VIRTUAL_ACCOUNT", "CASH", "POS", "LOAN_DISBURSEMENT", "OFFSET", "OTHER"]),
            new("amount", "Số tiền", AutomationFieldTypes.Number),
            new("allocated_amount", "Số đã phân bổ", AutomationFieldTypes.Number),
            new("received_date", "Ngày nhận tiền", AutomationFieldTypes.Date),
            new("transaction_no", "Số giao dịch", AutomationFieldTypes.String),
            new("project_id", "Dự án", AutomationFieldTypes.Id),
            new("sales_user_id", "Nhân viên kinh doanh", AutomationFieldTypes.Id),
        ], HasCustomer: true, HasOwner: true, CanCreateTask: true),
    ];

    private sealed record InstRow(long Id, long TransactionId, long LegalEntityId, long ProjectId, long SalesUserId, string InstallmentName, string Component,
        string Status, DateTime DueDate, decimal Outstanding, bool ScheduleActive);

    private const string InstSelect = """
        SELECT i.Id, i.TransactionId, i.LegalEntityId, i.ProjectId, p.SalesUserId, i.InstallmentName, i.Component, i.Status, CAST(i.DueDate AS datetime2) AS DueDate,
               i.AmountDue - i.AmountPaid - i.AmountWaived AS Outstanding,
               CAST(CASE WHEN p.IsCurrent = 1 AND p.Status = 'ACTIVE' AND p.IsDeleted = 0 THEN 1 ELSE 0 END AS bit) AS ScheduleActive
        FROM col.Installment i JOIN col.PaymentSchedule p ON p.Id = i.ScheduleId
        """;

    private async Task<AutomationFact?> InstallmentFactAsync(string trigger, string key, InstRow r, DateTime at, CancellationToken ct)
    {
        var deal = await deals.GetAsync(r.TransactionId, ct);
        if (deal is null || !deal.IsActive) return null;
        var fields = new Dictionary<string, object?>
        {
            ["installment_name"] = r.InstallmentName, ["component"] = r.Component, ["installment_status"] = r.Status, ["due_date"] = DateOnly.FromDateTime(r.DueDate),
            ["amount_outstanding"] = r.Outstanding, ["transaction_no"] = deal.TransactionNo, ["project_id"] = r.ProjectId, ["sales_user_id"] = r.SalesUserId,
        };
        return new AutomationFact(trigger, key, "col.Installment", r.Id, r.LegalEntityId, r.ProjectId, deal.PrimaryCustomerId, r.SalesUserId, null, fields, at);
    }

    public async Task<AutomationFact?> FromEventAsync(string triggerCode, OutboxEnvelope e, CancellationToken ct = default) =>
        triggerCode == "RECEIPT_CONFIRMED" && AutomationPayload.Root(e).Long("receiptId") is { } id
            ? await ReceiptFactAsync(triggerCode, $"evt:{e.EventId:N}", id, e.OccurredAt, ct) : null;

    private sealed record ReceiptRow(long Id, string ReceiptNo, long LegalEntityId, long? TransactionId, long? ProjectId, long? PayerCustomerId, string ReceiptChannel,
        decimal Amount, decimal AllocatedAmount, DateTime ReceivedDate, string Status);

    private async Task<AutomationFact?> ReceiptFactAsync(string trigger, string key, long id, DateTime at, CancellationToken ct)
    {
        var r = await FirstAsync<ReceiptRow>("""
            SELECT Id, ReceiptNo, LegalEntityId, TransactionId, ProjectId, PayerCustomerId, ReceiptChannel, Amount, AllocatedAmount,
                   CAST(ReceivedDate AS datetime2) AS ReceivedDate, Status
            FROM pay.ReceiptVoucher WHERE Id = @id AND IsDeleted = 0;
            """, new { id });
        if (r is null || r.Status != "CONFIRMED") return null;
        var deal = r.TransactionId is { } tx ? await deals.GetAsync(tx, ct) : null;
        var fields = new Dictionary<string, object?>
        {
            ["receipt_no"] = r.ReceiptNo, ["receipt_channel"] = r.ReceiptChannel, ["amount"] = r.Amount, ["allocated_amount"] = r.AllocatedAmount,
            ["received_date"] = DateOnly.FromDateTime(r.ReceivedDate), ["transaction_no"] = deal?.TransactionNo, ["project_id"] = r.ProjectId ?? deal?.ProjectId,
            ["sales_user_id"] = deal?.SalesUserId,
        };
        return new AutomationFact(trigger, key, "pay.ReceiptVoucher", r.Id, r.LegalEntityId, r.ProjectId ?? deal?.ProjectId,
            r.PayerCustomerId ?? deal?.PrimaryCustomerId, deal?.SalesUserId, null, fields, at);
    }

    public async Task<IReadOnlyList<AutomationFact>> ScanAsync(string triggerCode, int offset, DateTime utcNow, CancellationToken ct = default)
    {
        var today = DateOnly.FromDateTime(utcNow.AddHours(7));
        DateOnly target;
        string tag;
        switch (triggerCode)
        {
            case "INSTALLMENT_DUE_SOON": target = today.AddDays(offset); tag = "due"; break;
            case "INSTALLMENT_OVERDUE": target = today.AddDays(-offset); tag = "od"; break;
            default: return [];
        }
        var rows = await QueryAsync<InstRow>($"""
            {InstSelect}
            WHERE i.IsDeleted = 0 AND p.IsDeleted = 0 AND p.IsCurrent = 1 AND p.Status = 'ACTIVE'
              AND i.Status IN ('NOT_DUE','DUE','PARTIALLY_PAID','OVERDUE') AND i.DueDate = @target AND i.AmountDue - i.AmountPaid - i.AmountWaived > 0
            ORDER BY i.Id
            OFFSET 0 ROWS FETCH NEXT 1000 ROWS ONLY;
            """, new { target });
        var list = new List<AutomationFact>();
        foreach (var r in rows)
            if (await InstallmentFactAsync(triggerCode, $"inst:{r.Id}:{tag}:{r.DueDate:yyyyMMdd}:{offset}", r, utcNow, ct) is { } f) list.Add(f);
        return list;
    }

    public async Task<AutomationFact?> ReloadAsync(AutomationFact original, CancellationToken ct = default)
    {
        if (original.TriggerCode == "RECEIPT_CONFIRMED") return await ReceiptFactAsync(original.TriggerCode, original.EventKey, original.EntityId, original.OccurredAt, ct);
        var r = await FirstAsync<InstRow>($"{InstSelect} WHERE i.Id = @Id AND i.IsDeleted = 0;", new { Id = original.EntityId });
        // Paid, waived or a replaced schedule: the reminder no longer applies.
        if (r is null || !r.ScheduleActive || r.Outstanding <= 0 || r.Status is "PAID" or "WAIVED" or "CANCELLED") return null;
        return await InstallmentFactAsync(original.TriggerCode, original.EventKey, r, original.OccurredAt, ct);
    }
}
