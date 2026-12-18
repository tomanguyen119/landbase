using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;

namespace LandBase.Modules.Sales;

/// <summary>
/// Sales triggers for tenant-configured automation rules (ADR-081): a hold was created, a hold expires within N hours (schedule), a deposit was
/// fully paid. The salesperson of the deal is the owner; the buyer is the customer. Fields are codes, ids, amounts and dates only.
/// </summary>
internal sealed class SalesAutomationTriggers(IDbSession db) : RepositoryBase(db), IAutomationTriggerSource
{
    private static readonly string[] TxStatuses = ["QUEUED", "HOLD", "BOOKED", "DEPOSITED", "CONTRACT_DRAFTING", "CONTRACT_SIGNED", "HANDED_OVER", "CERTIFIED",
        "COMPLETED", "EXPIRED", "RELEASED", "CANCELLED", "TERMINATED", "SWAPPED_OUT"];

    private static List<AutomationField> DealFields() =>
    [
        new("transaction_no", "Số giao dịch", AutomationFieldTypes.String),
        new("transaction_status", "Trạng thái giao dịch", AutomationFieldTypes.Enum, TxStatuses),
        new("sales_channel", "Kênh bán", AutomationFieldTypes.Enum, ["DIRECT", "AGENCY"]),
        new("project_id", "Dự án", AutomationFieldTypes.Id),
        new("property_id", "Sản phẩm", AutomationFieldTypes.Id),
        new("sales_user_id", "Nhân viên kinh doanh", AutomationFieldTypes.Id),
    ];

    public IReadOnlyList<AutomationTrigger> Triggers { get; } =
    [
        new("HOLD_CREATED", "Có giữ chỗ mới", "SALES", AutomationTrigger.KindEvent, "Transaction.StatusChanged", "sal.Transaction",
            [.. DealFields(), new("hold_no", "Số giữ chỗ", AutomationFieldTypes.String), new("hold_expires_date", "Ngày hết hạn giữ chỗ", AutomationFieldTypes.Date)],
            HasCustomer: true, HasOwner: true, CanCreateTask: true),
        new("HOLD_EXPIRING", "Giữ chỗ sắp hết hạn (trong N giờ)", "SALES", AutomationTrigger.KindSchedule, null, "sal.Transaction",
            [.. DealFields(), new("hold_no", "Số giữ chỗ", AutomationFieldTypes.String), new("hold_expires_date", "Ngày hết hạn giữ chỗ", AutomationFieldTypes.Date),
             new("hold_expires_time", "Giờ hết hạn (giờ VN)", AutomationFieldTypes.String)],
            HasCustomer: true, HasOwner: true, CanCreateTask: true, OffsetUnit: "HOURS", OffsetMin: 1, OffsetMax: 72),
        new("DEPOSIT_PAID", "Khách đã nộp đủ tiền cọc", "SALES", AutomationTrigger.KindEvent, "Deposit.Paid", "sal.Transaction",
            [.. DealFields(), new("deposit_no", "Số đặt cọc", AutomationFieldTypes.String), new("deposit_amount", "Số tiền cọc", AutomationFieldTypes.Number)],
            HasCustomer: true, HasOwner: true, CanCreateTask: true),
    ];

    private sealed record DealRow(long Id, string TransactionNo, long LegalEntityId, long ProjectId, long PropertyId, long PrimaryCustomerId, long SalesUserId,
        string SalesChannel, string Status, string? HoldNo, long? HoldId, DateTime? HoldExpiresAt, string? HoldStatus);

    private const string DealSelect = """
        SELECT t.Id, t.TransactionNo, t.LegalEntityId, t.ProjectId, t.PropertyId, t.PrimaryCustomerId, t.SalesUserId, t.SalesChannel, t.Status,
               h.HoldNo, h.Id AS HoldId, h.ExpiresAt AS HoldExpiresAt, h.Status AS HoldStatus
        FROM sal.[Transaction] t
        OUTER APPLY (SELECT TOP (1) Id, HoldNo, ExpiresAt, Status FROM sal.Hold WHERE TransactionId = t.Id AND IsDeleted = 0 ORDER BY Id DESC) h
        """;

    private Task<DealRow?> DealAsync(long id) => FirstAsync<DealRow>($"{DealSelect} WHERE t.Id = @id AND t.IsDeleted = 0;", new { id });

    private static AutomationFact Fact(string trigger, string key, DealRow d, DateTime at, IDictionary<string, object?>? extra = null)
    {
        var fields = new Dictionary<string, object?>
        {
            ["transaction_no"] = d.TransactionNo, ["transaction_status"] = d.Status, ["sales_channel"] = d.SalesChannel, ["project_id"] = d.ProjectId,
            ["property_id"] = d.PropertyId, ["sales_user_id"] = d.SalesUserId, ["hold_no"] = d.HoldNo,
            ["hold_expires_date"] = d.HoldExpiresAt is { } e ? DateOnly.FromDateTime(e.AddHours(7)) : null,
            ["hold_expires_time"] = d.HoldExpiresAt is { } t ? t.AddHours(7).ToString("HH:mm dd/MM/yyyy") : null,
        };
        foreach (var (k, v) in extra ?? new Dictionary<string, object?>()) fields[k] = v;
        return new AutomationFact(trigger, key, "sal.Transaction", d.Id, d.LegalEntityId, d.ProjectId, d.PrimaryCustomerId, d.SalesUserId, null, fields, at);
    }

    public async Task<AutomationFact?> FromEventAsync(string triggerCode, OutboxEnvelope e, CancellationToken ct = default)
    {
        var p = AutomationPayload.Root(e);
        switch (triggerCode)
        {
            case "HOLD_CREATED":
                if (p.Str("toStatus") != "HOLD" || p.Str("fromStatus") is not (null or "QUEUED")) return null;
                return p.Long("transactionId") is { } tx && await DealAsync(tx) is { } d ? Fact(triggerCode, $"evt:{e.EventId:N}", d, e.OccurredAt) : null;
            case "DEPOSIT_PAID":
                if (p.Long("transactionId") is not { } txId || await DealAsync(txId) is not { } deal) return null;
                return Fact(triggerCode, $"evt:{e.EventId:N}", deal, e.OccurredAt,
                    new Dictionary<string, object?> { ["deposit_no"] = p.Str("depositNo"), ["deposit_amount"] = p.Dec("amount") });
            default:
                return null;
        }
    }

    public async Task<IReadOnlyList<AutomationFact>> ScanAsync(string triggerCode, int offset, DateTime utcNow, CancellationToken ct = default)
    {
        if (triggerCode != "HOLD_EXPIRING") return [];
        var rows = await QueryAsync<DealRow>("""
            SELECT TOP (500) t.Id, t.TransactionNo, t.LegalEntityId, t.ProjectId, t.PropertyId, t.PrimaryCustomerId, t.SalesUserId, t.SalesChannel, t.Status,
                   h.HoldNo, h.Id AS HoldId, h.ExpiresAt AS HoldExpiresAt, h.Status AS HoldStatus
            FROM sal.Hold h JOIN sal.[Transaction] t ON t.Id = h.TransactionId AND t.IsDeleted = 0
            WHERE h.IsDeleted = 0 AND h.Status = 'ACTIVE' AND h.ExpiresAt > @utcNow AND h.ExpiresAt <= DATEADD(HOUR, @offset, @utcNow)
            ORDER BY h.ExpiresAt;
            """, new { utcNow, offset });
        return rows.Select(d => Fact(triggerCode, $"hold:{d.HoldId}:{d.HoldExpiresAt:yyyyMMddHHmm}", d, utcNow)).ToList();
    }

    public async Task<AutomationFact?> ReloadAsync(AutomationFact original, CancellationToken ct = default)
    {
        if (await DealAsync(original.EntityId) is not { } d) return null;
        if (original.TriggerCode == "HOLD_EXPIRING" && d.HoldStatus != "ACTIVE") return null;
        var extra = original.Fields.Where(f => f.Key is "deposit_no" or "deposit_amount").ToDictionary(f => f.Key, f => f.Value);
        return Fact(original.TriggerCode, original.EventKey, d, original.OccurredAt, extra);
    }
}
