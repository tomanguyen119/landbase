using LandBase.Modules.Project.Contracts;
using LandBase.Modules.Reporting.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Modules.Reporting;

/// <param name="Target">ADR-102: the approved target of the figure for the period and scope (only with rpt.target.view, only for targetable metrics).</param>
public sealed record KpiDto(string Code, string Group, string Name, string Definition, string Unit, string ValueType, string TimeKind, decimal? Value,
    Targets.TargetComparisonDto? Target = null);
public sealed record DashboardDto(DateOnly From, DateOnly To, DateOnly AsOf, long? ProjectId, IReadOnlyList<KpiDto> Kpis, int HiddenCount);

/// <summary>
/// One figure of the dictionary (07 §5): computed from one rpt view with a fixed filter, either as of today (AS_OF) or over the period on the
/// view's time key (PERIOD); FORMULA figures are ratios of two others. SQL fragments are constants – no request text reaches the SQL.
/// </summary>
internal sealed record Metric(string Code, string Group, string Name, string Definition, string Unit, string ValueType, string Permission, string View,
    string Aggregate, string Filter, string? TimeKey, string? Numerator = null, string? Denominator = null)
{
    public bool IsFormula => Numerator is not null;
    public string TimeKind => IsFormula ? "FORMULA" : TimeKey is null ? "AS_OF" : "PERIOD";
}

/// <summary>
/// Executive dashboard of M01 slice 1 (ADR-025): the core figures of 07 for inventory, sales, contracts, CRM, collection and handover, over the
/// legal entities of the working context (RLS) and the projects the user may see for each figure's source permission. A figure whose source
/// permission the user lacks is left out (counted in HiddenCount), never shown as zero. Read-only; AI is not involved.
/// </summary>
public sealed class DashboardService(IDbSession db, IPermissionChecker permissions, IProjectAccess access, IClock clock, Targets.TargetComparer targets)
    : RepositoryBase(db)
{
    private const string Prop = "prop.property.view", Sal = "sal.transaction.view", Ctr = "ctr.contract.view", Crm = "crm.lead.view",
        Pay = "pay.receipt.view", Col = "col.schedule.view", Hdo = "hdo.plan.view", Def = "hdo.defect.view";
    private const string Open = "v.Status IN ('DUE','PARTIALLY_PAID','OVERDUE') AND v.OutstandingAmount > 0";

    internal static readonly Metric[] Catalogue =
    [
        new("INV_UNITS_TOTAL", "INVENTORY", "Tổng số sản phẩm", "Số sản phẩm chưa xóa", "COUNT", "A", Prop, "vw_Property", "COUNT(*)", "1 = 1", null),
        new("INV_UNITS_AVAILABLE", "INVENTORY", "Sản phẩm đang mở bán còn trống", "Trạng thái bán AVAILABLE (không gồm khóa, chưa mở bán)", "COUNT", "A", Prop,
            "vw_Property", "COUNT(*)", "v.SalesStatus = 'AVAILABLE'", null),
        new("INV_UNITS_IN_PROCESS", "INVENTORY", "Sản phẩm đang giao dịch chưa ký", "Trạng thái bán HOLD, BOOKED, DEPOSITED", "COUNT", "A", Prop, "vw_Property",
            "COUNT(*)", "v.SalesStatus IN ('HOLD','BOOKED','DEPOSITED')", null),
        new("INV_UNITS_SOLD", "INVENTORY", "Sản phẩm đã ký HĐ (lũy kế)", "Trạng thái bán CONTRACT_SIGNED, LIQUIDATING", "COUNT", "C", Prop, "vw_Property",
            "COUNT(*)", "v.SalesStatus IN ('CONTRACT_SIGNED','LIQUIDATING')", null),
        new("INV_UNITS_PAYMENT_OVERDUE", "INVENTORY", "Sản phẩm đã bán đang quá hạn thanh toán", "Trạng thái thanh toán OVERDUE", "COUNT", "A", Prop,
            "vw_Property", "COUNT(*)", "v.PaymentStatus = 'OVERDUE'", null),

        new("SAL_HOLDS_CREATED", "SALES", "Lượt giữ chỗ", "Sự kiện tạo giữ chỗ trong kỳ", "COUNT", "A", Sal, "vw_TransactionEvent", "COUNT(*)",
            "v.EventType = 'HOLD_CREATED'", "EventDate"),
        new("SAL_DEPOSITS", "SALES", "Giao dịch đặt cọc", "Sự kiện chuyển sang DEPOSITED (đã nhận đủ cọc) trong kỳ", "COUNT", "A", Sal, "vw_TransactionEvent",
            "COUNT(*)", "v.EventType = 'DEPOSITED'", "EventDate"),
        new("SAL_HOLD_TO_DEPOSIT_RATE", "SALES", "Tỷ lệ giữ chỗ → cọc", "Đặt cọc / giữ chỗ cùng kỳ (không theo cohort)", "PERCENT", "A", Sal, "", "", "", null,
            "SAL_DEPOSITS", "SAL_HOLDS_CREATED"),
        new("SAL_CANCELLATIONS", "SALES", "Giao dịch hủy / chấm dứt", "Sự kiện CANCELLED hoặc chấm dứt HĐ trong kỳ", "COUNT", "A", Sal, "vw_TransactionEvent",
            "COUNT(*)", "v.EventType IN ('CANCELLED','CONTRACT_TERMINATED')", "EventDate"),
        new("SAL_UNITS_SOLD", "SALES", "Số sản phẩm bán (ký HĐ)", "HĐ bán chính ký trong kỳ (theo ngày ký)", "COUNT", "C", Ctr, "vw_Contract", "COUNT(*)",
            "v.IsMainSaleContract = 1 AND v.SignedDate IS NOT NULL AND v.Status IN ('SIGNED','LIQUIDATED','TERMINATED')", "SignedDate"),
        new("SAL_CONTRACT_VALUE", "SALES", "Doanh số ký (trước VAT)", "Giá trị HĐ bán chính ký trong kỳ, sau chiết khấu, chưa VAT, không phí bảo trì", "VND",
            "C", Ctr, "vw_Contract", "SUM(v.ContractValueExVat)",
            "v.IsMainSaleContract = 1 AND v.SignedDate IS NOT NULL AND v.Status IN ('SIGNED','LIQUIDATED','TERMINATED')", "SignedDate"),
        new("CTR_PENDING_SIGN_COUNT", "SALES", "HĐ chờ ký", "HĐ đã duyệt / đã gửi ký, chưa ký", "COUNT", "A", Ctr, "vw_Contract", "COUNT(*)",
            "v.Status IN ('APPROVED','SENT_FOR_SIGNING')", null),

        new("CRM_LEADS_NEW", "CRM", "Lead mới", "Lead tạo trong kỳ, không tính lead trùng", "COUNT", "A", Crm, "vw_Lead", "COUNT(*)", "v.Status <> 'DUPLICATE'",
            "CreatedDate"),
        new("CRM_LEADS_UNCONTACTED", "CRM", "Lead chưa liên hệ", "Lead NEW chưa có lần liên hệ đầu", "COUNT", "A", Crm, "vw_Lead", "COUNT(*)",
            "v.Status = 'NEW' AND v.FirstContactedAt IS NULL", null),

        new("COL_CASH_IN", "COLLECTION", "Tiền thực thu (theo HĐ)", "Tiền đã phân bổ vào cọc và tiền gốc theo ngày tiền về, gồm dòng đảo", "VND", "A", Pay,
            "vw_CollectionReceipt", "SUM(v.Amount)", "v.Component IN ('DEPOSIT','PRINCIPAL')", "ReceiptDate"),
        new("COL_CASH_IN_TOTAL", "COLLECTION", "Tổng tiền đã thu & phân bổ", "Mọi thành phần (gồm phí bảo trì thu hộ)", "VND", "A", Pay, "vw_CollectionReceipt",
            "SUM(v.Amount)", "1 = 1", "ReceiptDate"),
        new("COL_DUE", "COLLECTION", "Phải thu đến hạn (dư nợ)", "Dư nợ các đợt đã đến hạn của lịch hiện hành", "VND", "A", Col, "vw_Installment",
            "SUM(v.OutstandingAmount)", $"v.DueDate <= @today AND {Open}", null),
        new("COL_OVERDUE", "COLLECTION", "Nợ quá hạn", "Dư nợ các đợt đã qua hạn và ân hạn", "VND", "A", Col, "vw_Installment", "SUM(v.OutstandingAmount)",
            $"DATEADD(DAY, v.GraceDays, v.DueDate) < @today AND {Open}", null),
        new("COL_OVERDUE_RATIO", "COLLECTION", "Tỷ lệ quá hạn", "Nợ quá hạn / phải thu đến hạn", "PERCENT", "A", Col, "", "", "", null, "COL_OVERDUE", "COL_DUE"),

        new("HDO_UNITS_DUE", "HANDOVER", "Sản phẩm đến hạn bàn giao", "Lần bàn giao có ngày dự kiến trong kỳ (không gồm rút khỏi kế hoạch)", "COUNT", "P", Hdo,
            "vw_HandoverItem", "COUNT(*)", "v.Status <> 'WITHDRAWN'", "PlannedDate"),
        new("HDO_HANDED_OVER", "HANDOVER", "Sản phẩm đã bàn giao", "Bàn giao hoàn tất trong kỳ (kể cả bàn giao còn tồn tại)", "COUNT", "A", Hdo,
            "vw_HandoverItem", "COUNT(*)", "v.Status IN ('HANDED_OVER','HANDED_OVER_WITH_DEFECTS')", "HandedOverDate"),
        new("HDO_OPEN_DEFECTS", "HANDOVER", "Lỗi bàn giao đang mở", "Lỗi chưa đóng, chưa hủy", "COUNT", "A", Def, "vw_HandoverDefect", "COUNT(*)",
            "v.IsOpen = 1", null),
    ];

    public async Task<DashboardDto> GetAsync(long? projectId, DateOnly? from, DateOnly? to, CancellationToken ct = default)
    {
        permissions.Ensure(ReportingPermissions.DashboardView);
        var today = clock.BusinessToday;
        var end = to ?? today;
        var start = from ?? new DateOnly(end.Year, end.Month, 1);
        if (end < start) throw ValidationException.For("to", "Ngày kết thúc không được trước ngày bắt đầu.");
        if (end.DayNumber - start.DayNumber > 3 * 366) throw ValidationException.For("from", "Kỳ tối đa 3 năm.");
        var values = new Dictionary<string, decimal?>();
        var scopes = new Dictionary<string, ProjectAccess>();
        var shown = new List<KpiDto>();
        var hidden = 0;
        var targetsVisible = targets.CanView;
        foreach (var m in Catalogue)
        {
            if (!permissions.Has(m.Permission)) { hidden++; continue; }
            if (!scopes.TryGetValue(m.Permission, out var scope)) scopes[m.Permission] = scope = await access.ForPermissionAsync(m.Permission, ct);
            if (projectId is { } pid && !scope.Allows(pid)) { hidden++; continue; }
            decimal? value;
            if (m.IsFormula)
            {
                var (n, d) = (values.GetValueOrDefault(m.Numerator!), values.GetValueOrDefault(m.Denominator!));
                value = n is null || d is null or 0 ? null : Math.Round(n.Value * 100m / d.Value, 2);
            }
            else value = await ValueAsync(m, scope, projectId, start, end);
            values[m.Code] = value;
            var target = targetsVisible && Targets.TargetService.Targetable.ContainsKey(m.Code)
                ? await targets.CompareAsync(m.Code, start, end, projectId, null, scope, value) : null;
            shown.Add(new KpiDto(m.Code, m.Group, m.Name, m.Definition, m.Unit, m.ValueType, m.TimeKind, value, target));
        }
        return new DashboardDto(start, end, today, projectId, shown, hidden);
    }

    /// <summary>One non-formula figure over [start, end] within the caller's project scope for its permission (NullRule ZERO, 07 §2).</summary>
    internal async Task<decimal?> ValueAsync(Metric m, ProjectAccess scope, long? projectId, DateOnly start, DateOnly end)
    {
        var time = m.TimeKey is null ? "" : $" AND v.{m.TimeKey} BETWEEN @start AND @end";
        var value = await ScalarAsync<decimal?>($"""
            SELECT CAST({m.Aggregate} AS decimal(19,4)) FROM rpt.{m.View} v
            WHERE (@all = 1 OR v.ProjectId IN @ids) AND (@projectId IS NULL OR v.ProjectId = @projectId) AND {m.Filter}{time};
            """, new { all = scope.All, ids = scope.ProjectIds.DefaultIfEmpty(-1).ToArray(), projectId, start, end, today = clock.BusinessToday });
        return value ?? 0m;
    }
}
