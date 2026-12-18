namespace LandBase.Modules.Reporting;

/// <summary>Column types of the Report Studio: they decide the filter operators and how a filter value is parsed.</summary>
internal static class StudioType
{
    public const string Text = "TEXT", Id = "ID", Date = "DATE", Month = "MONTH", Money = "MONEY", Number = "NUMBER", Bool = "BOOL";

    public static IReadOnlyList<string> FilterOps(string type) => type switch
    {
        Text => ["eq", "in", "contains"],
        Id => ["eq", "in"],
        Bool => ["eq"],
        Month => ["eq", "in", "between", "gte", "lte"],
        _ => ["eq", "between", "gte", "lte"],   // DATE, MONEY, NUMBER
    };
}

/// <summary>
/// One whitelisted column of a dataset. <see cref="Sql"/> is a constant expression over the view alias <c>v</c> – nothing from the request is
/// ever spliced into SQL; the request only picks columns by key. <see cref="Aggregations"/> empty ⇒ the column is not a measure.
/// </summary>
internal sealed record StudioColumn(string Key, string Label, string Type, string Sql, bool Dimension, string[] Aggregations, string[]? Values = null);

/// <summary>
/// One dataset of the studio (ADR-073): one rpt view, its source permission (the same as the dashboard figure on that view) and the whitelisted
/// columns. Every view has ProjectId, so the caller's project scope for the source permission applies like on the dashboard; legal entities
/// come from row-level security (working context).
/// </summary>
internal sealed record StudioDataset(string Code, string Name, string Description, string Permission, string View, StudioColumn[] Columns)
{
    public StudioColumn? Find(string? key) =>
        key is null ? null : Columns.FirstOrDefault(c => string.Equals(c.Key, key.Trim(), StringComparison.OrdinalIgnoreCase));
}

/// <summary>The code-defined catalogue (no user SQL, no tenant-defined source in this slice).</summary>
internal static class StudioCatalogue
{
    private static readonly string[] Count = ["count"], Money = ["sum", "avg", "count"];

    private static StudioColumn Dim(string key, string label, string type, string? sql = null, string[]? values = null) =>
        new(key, label, type, sql ?? $"v.{key}", true, [], values);
    private static StudioColumn MonthOf(string key, string label, string dateColumn) =>
        new(key, label, StudioType.Month, $"CONVERT(char(7), v.{dateColumn}, 126)", true, []);
    private static StudioColumn Measure(string key, string label, string type = StudioType.Money) => new(key, label, type, $"v.{key}", false, Money);
    private static StudioColumn Rows(string label) => new("Id", label, StudioType.Number, "v.Id", false, Count);
    private static StudioColumn Project => Dim("ProjectId", "Dự án", StudioType.Id);
    private static StudioColumn LegalEntity => Dim("LegalEntityId", "Pháp nhân", StudioType.Id);

    private static readonly string[] SalesStatus = ["NOT_RELEASED", "READY_FOR_SALE", "AVAILABLE", "LOCKED", "HOLD", "BOOKED", "DEPOSITED",
        "CONTRACT_SIGNED", "LIQUIDATING", "CANCELLED"];
    private static readonly string[] PaymentStatus = ["NONE", "ON_TRACK", "AWAITING_PAYMENT", "PARTIALLY_PAID", "OVERDUE", "FULLY_PAID",
        "REFUND_PROCESSING", "REFUNDED"];
    private static readonly string[] ConstructionStatus = ["NOT_STARTED", "FOUNDATION", "STRUCTURE", "FINISHING", "INTERNAL_INSPECTION",
        "AWAITING_ACCEPTANCE", "TECHNICALLY_ACCEPTED", "HANDOVER_READY", "NOT_HANDOVER_READY"];
    private static readonly string[] HandoverStatus = ["NOT_PLANNED", "PENDING_ELIGIBILITY", "ELIGIBLE", "AWAITING_REGISTRATION", "SCHEDULED",
        "NOTIFIED", "INSPECTING", "MINUTES_DRAFTING", "HANDED_OVER_WITH_DEFECTS", "HANDED_OVER", "REFUSED", "POSTPONED", "APPOINTMENT_CANCELLED"];
    private static readonly string[] EventType = ["QUEUED", "HOLD_CREATED", "BOOKED", "DEPOSITED", "CONTRACT_DRAFTING", "CONTRACT_SIGNED",
        "HANDED_OVER", "CERTIFIED", "COMPLETED", "EXPIRED", "RELEASED", "CANCELLED", "CONTRACT_TERMINATED", "SWAPPED_OUT"];
    private static readonly string[] Component = ["DEPOSIT", "PRINCIPAL", "MAINTENANCE_FEE", "CERTIFICATE_FEE", "LATE_INTEREST", "OTHER"];

    public static readonly StudioDataset[] Datasets =
    [
        new("INVENTORY", "Bảng hàng theo trạng thái", "Mỗi dòng nguồn là một sản phẩm chưa xóa, theo các chiều trạng thái hiện tại",
            "prop.property.view", "vw_Property",
        [
            Project, LegalEntity, Dim("SubdivisionId", "Phân khu", StudioType.Id),
            Dim("SalesStatus", "Trạng thái bán", StudioType.Text, values: SalesStatus),
            Dim("PaymentStatus", "Trạng thái thanh toán", StudioType.Text, values: PaymentStatus),
            Dim("ConstructionStatus", "Trạng thái xây dựng", StudioType.Text, values: ConstructionStatus),
            Dim("HandoverStatus", "Trạng thái bàn giao", StudioType.Text, values: HandoverStatus),
            Rows("Số sản phẩm"),
        ]),
        new("SALES_EVENTS", "Sự kiện giao dịch bán hàng", "Mỗi dòng nguồn là một lần đổi trạng thái giao dịch (giữ chỗ, cọc, ký, hủy…), theo ngày giờ Việt Nam",
            "sal.transaction.view", "vw_TransactionEvent",
        [
            Project, LegalEntity, Dim("SubdivisionId", "Phân khu", StudioType.Id),
            Dim("SalesChannel", "Kênh bán", StudioType.Text, values: ["DIRECT", "AGENCY"]),
            Dim("AgencyPartnerId", "Đại lý", StudioType.Id),
            Dim("EventType", "Sự kiện", StudioType.Text, values: EventType),
            Dim("EventDate", "Ngày sự kiện", StudioType.Date), MonthOf("EventMonth", "Tháng sự kiện", "EventDate"),
            Rows("Số sự kiện"),
        ]),
        new("CONTRACTS", "Hợp đồng", "Mỗi dòng nguồn là một hợp đồng chưa xóa; giá trị trước / sau VAT theo hợp đồng",
            "ctr.contract.view", "vw_Contract",
        [
            Project, LegalEntity, Dim("SubdivisionId", "Phân khu", StudioType.Id),
            Dim("ContractKind", "Loại hợp đồng", StudioType.Text,
                values: ["SALE_APARTMENT", "SALE_HOUSE", "LAND_USE_TRANSFER", "DEPOSIT_AGREEMENT", "APPENDIX", "LIQUIDATION"]),
            Dim("Status", "Trạng thái", StudioType.Text, values: ["DRAFT", "CHECKING", "LEGAL_REVIEW", "PENDING_APPROVAL", "APPROVED",
                "SENT_FOR_SIGNING", "SIGNED", "LIQUIDATED", "TERMINATED", "CANCELLED"]),
            Dim("IsMainSaleContract", "HĐ bán chính", StudioType.Bool),
            Dim("SignedDate", "Ngày ký", StudioType.Date), MonthOf("SignedMonth", "Tháng ký", "SignedDate"),
            Measure("ContractValueExVat", "Giá trị HĐ trước VAT"), Measure("ContractValueIncVat", "Giá trị HĐ gồm VAT"),
            Rows("Số hợp đồng"),
        ]),
        new("INSTALLMENTS", "Công nợ theo đợt thanh toán", "Mỗi dòng nguồn là một đợt của lịch thanh toán hiện hành (không gồm đợt hủy)",
            "col.schedule.view", "vw_Installment",
        [
            Project, LegalEntity, Dim("TransactionId", "Giao dịch", StudioType.Id),
            Dim("Component", "Thành phần", StudioType.Text, values: Component),
            Dim("Status", "Trạng thái đợt", StudioType.Text, values: ["NOT_DUE", "DUE", "PARTIALLY_PAID", "PAID", "OVERDUE", "WAIVED"]),
            Dim("DueDate", "Ngày đến hạn", StudioType.Date), MonthOf("DueMonth", "Tháng đến hạn", "DueDate"),
            Measure("AmountDue", "Số phải thu"), Measure("AmountPaid", "Số đã thu"), Measure("AmountWaived", "Số miễn giảm"),
            Measure("OutstandingAmount", "Dư nợ"),
            Rows("Số đợt"),
        ]),
        new("RECEIPTS", "Tiền đã thu và phân bổ", "Mỗi dòng nguồn là một dòng phân bổ phiếu thu vào đợt (dòng đảo là số âm), theo ngày tiền về",
            "pay.receipt.view", "vw_CollectionReceipt",
        [
            Project, LegalEntity, Dim("TransactionId", "Giao dịch", StudioType.Id),
            Dim("Component", "Thành phần", StudioType.Text, values: Component),
            Dim("Method", "Cách phân bổ", StudioType.Text, values: ["DEPOSIT_SINGLE", "RULE", "MANUAL", "REVERSAL"]),
            Dim("ReceiptDate", "Ngày tiền về", StudioType.Date), MonthOf("ReceiptMonth", "Tháng tiền về", "ReceiptDate"),
            Measure("Amount", "Số tiền phân bổ"),
            Rows("Số dòng phân bổ"),
        ]),
        new("LEADS", "Lead", "Mỗi dòng nguồn là một lead chưa xóa (không có tên, số điện thoại, email); lead chưa gắn dự án chỉ người được xem mọi dự án thấy",
            "crm.lead.view", "vw_Lead",
        [
            Project, LegalEntity,
            Dim("SourceChannel", "Nguồn", StudioType.Text, values: ["WEBSITE", "FACEBOOK", "ZALO", "GOOGLE", "TIKTOK", "EVENT", "REFERRAL", "AGENCY",
                "WALK_IN", "HOTLINE", "IMPORT", "OTHER"]),
            Dim("Status", "Trạng thái", StudioType.Text, values: ["NEW", "CONTACTING", "QUALIFIED", "UNQUALIFIED", "CONVERTED", "DUPLICATE", "LOST"]),
            Dim("AgencyPartnerId", "Đại lý", StudioType.Id),
            Dim("CreatedDate", "Ngày tạo", StudioType.Date), MonthOf("CreatedMonth", "Tháng tạo", "CreatedDate"),
            Rows("Số lead"),
        ]),
    ];

    public static StudioDataset? Find(string? code) =>
        code is null ? null : Datasets.FirstOrDefault(d => string.Equals(d.Code, code.Trim(), StringComparison.OrdinalIgnoreCase));
}
