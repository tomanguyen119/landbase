namespace LandBase.Modules.Reporting;

/// <summary>Column types of the Report Studio: they decide the filter operators and how a filter value is parsed.</summary>
internal static class StudioType
{
    public const string Text = "TEXT", Id = "ID", Date = "DATE", Month = "MONTH", Money = "MONEY", Number = "NUMBER", Bool = "BOOL";
    /// <summary>Result-only types (ADR-078): date buckets and calculated percentages; never a filter column.</summary>
    public const string Quarter = "QUARTER", Year = "YEAR", Percent = "PERCENT";

    public static IReadOnlyList<string> FilterOps(string type) => type switch
    {
        Text => ["eq", "in", "contains"],
        Id => ["eq", "in"],
        Bool => ["eq"],
        Month => ["eq", "in", "between", "gte", "lte"],
        _ => ["eq", "between", "gte", "lte"],   // DATE, MONEY, NUMBER
    };
}

/// <summary>Aggregations of the studio (ADR-073, ADR-078). Each column whitelists its own.</summary>
internal static class StudioAgg
{
    public const string Count = "count", CountDistinct = "count_distinct", Sum = "sum", Avg = "avg", Min = "min", Max = "max";
    public static readonly string[] All = [Count, CountDistinct, Sum, Avg, Min, Max];
}

/// <summary>Date buckets for a DATE column used as a dimension ("Column:bucket", ADR-078). View dates are already Vietnam business dates.</summary>
internal static class StudioBucket
{
    public const string Day = "day", Week = "week", Month = "month", Quarter = "quarter", Year = "year";
    public static readonly string[] All = [Day, Week, Month, Quarter, Year];

    /// <summary>Constant SQL over a constant column expression (the week starts on Monday: 1900-01-01 was a Monday).</summary>
    public static (string Sql, string Type, string Label) Apply(string bucket, string sql, string label) => bucket switch
    {
        Day => (sql, StudioType.Date, $"{label} (ngày)"),
        Week => ($"DATEADD(DAY, -(DATEDIFF(DAY, CAST('19000101' AS date), {sql}) % 7), {sql})", StudioType.Date, $"{label} (tuần, từ thứ Hai)"),
        Month => ($"CONVERT(char(7), {sql}, 126)", StudioType.Month, $"{label} (tháng)"),
        Quarter => ($"CONCAT(YEAR({sql}), '-Q', DATEPART(QUARTER, {sql}))", StudioType.Quarter, $"{label} (quý)"),
        _ => ($"CAST(YEAR({sql}) AS char(4))", StudioType.Year, $"{label} (năm)"),
    };
}

/// <summary>
/// One whitelisted column of a dataset. <see cref="Sql"/> is a constant expression over the view alias <c>v</c> – nothing from the request is
/// ever spliced into SQL; the request only picks columns by key. <see cref="Aggregations"/> empty ⇒ the column is not a measure.
/// </summary>
internal sealed record StudioColumn(string Key, string Label, string Type, string Sql, bool Dimension, string[] Aggregations, string[]? Values = null)
{
    /// <summary>DATE dimensions can be bucketed by day / week / month / quarter / year.</summary>
    public bool Bucketable => Dimension && Type == StudioType.Date;

    /// <summary>The column holds a code of this tenant catalogue (ADR-082): results carry the tenant's labels, filters keep the codes (ADR-084).</summary>
    public string? Catalogue { get; init; }

    /// <summary>Custom-field column (ADR-084): the entity type it belongs to (PROPERTY, CONTRACT, LEAD, PROJECT…), else null.</summary>
    public string? CustomEntity { get; init; }

    /// <summary>A constant LEFT JOIN the column needs (custom-field values); built from catalogue / definition ids only, never from the request.</summary>
    public string? Join { get; init; }

    /// <summary>Labels of the codes of a SELECT custom field (code → label, inactive options included).</summary>
    public IReadOnlyDictionary<string, string>? ValueLabels { get; init; }

    /// <summary>Values are internal user ids (USER custom field): results carry the users' names.</summary>
    public bool UserRef { get; init; }

    /// <summary>The join is limited to the projects of prj.project.view (project custom fields): parameters @cfpAll / @cfpIds.</summary>
    public bool ProjectScoped { get; init; }
}

/// <summary>
/// One dataset of the studio (ADR-073): one rpt view, its source permission (the same as the dashboard figure on that view) and the whitelisted
/// columns. Every view has ProjectId, so the caller's project scope for the source permission applies like on the dashboard; legal entities
/// come from row-level security (working context).
/// </summary>
internal sealed record StudioDataset(string Code, string Name, string Description, string Permission, string View, StudioColumn[] Columns)
{
    /// <summary>
    /// The business date a dashboard date range applies to by default (ADR-096, BQ-170): declared per dataset (sales = contract signing date,
    /// receipts = the day the money arrived, debt / aging = due date, leads = created, commission = earned, purchases = order date) – never "the
    /// first date column". The dashboard owner may still choose another DATE column per widget. Null = the dataset has no date.
    /// </summary>
    public string? DefaultDateColumn { get; init; }

    public StudioColumn? Find(string? key) =>
        key is null ? null : Columns.FirstOrDefault(c => string.Equals(c.Key, key.Trim(), StringComparison.OrdinalIgnoreCase));
}

/// <summary>The code-defined catalogue (no user SQL, no tenant-defined source).</summary>
internal static class StudioCatalogue
{
    private static readonly string[] Count = [StudioAgg.Count],
        Money = [StudioAgg.Sum, StudioAgg.Avg, StudioAgg.Min, StudioAgg.Max, StudioAgg.Count],
        Distinct = [StudioAgg.CountDistinct],
        DateAggs = [StudioAgg.Min, StudioAgg.Max];

    private static StudioColumn Dim(string key, string label, string type, string? sql = null, string[]? values = null) =>
        new(key, label, type, sql ?? $"v.{key}", true, type switch { StudioType.Id => Distinct, StudioType.Date => DateAggs, _ => [] }, values);
    private static StudioColumn MonthOf(string key, string label, string dateColumn) =>
        new(key, label, StudioType.Month, $"CONVERT(char(7), v.{dateColumn}, 126)", true, []);
    private static StudioColumn Measure(string key, string label, string type = StudioType.Money) => new(key, label, type, $"v.{key}", false, Money);
    /// <summary>A 0/1 flag: a dimension (filter / group) and a measure (sum = how many rows have it).</summary>
    private static StudioColumn Flag(string key, string label) => new(key, label, StudioType.Number, $"v.{key}", true, [StudioAgg.Sum, StudioAgg.Avg]);
    private static StudioColumn Rows(string label) => new("Id", label, StudioType.Number, "v.Id", false, Count);
    private static StudioColumn Project => Dim("ProjectId", "Dự án", StudioType.Id);
    private static StudioColumn LegalEntity => Dim("LegalEntityId", "Pháp nhân", StudioType.Id);

    private static readonly string[] SalesStatus = ["NOT_RELEASED", "READY_FOR_SALE", "AVAILABLE", "LOCKED", "SUSPENDED", "HOLD", "BOOKED", "DEPOSITED",
        "CONTRACT_SIGNED", "LIQUIDATING", "CANCELLED"];
    private static readonly string[] PaymentStatus = ["NONE", "ON_TRACK", "AWAITING_PAYMENT", "PARTIALLY_PAID", "OVERDUE", "FULLY_PAID",
        "REFUND_PROCESSING", "REFUNDED"];
    private static readonly string[] ConstructionStatus = ["NOT_STARTED", "FOUNDATION", "STRUCTURE", "FINISHING", "INTERNAL_INSPECTION",
        "AWAITING_ACCEPTANCE", "TECHNICALLY_ACCEPTED", "HANDOVER_READY", "NOT_HANDOVER_READY"];
    private static readonly string[] HandoverStatus = ["NOT_PLANNED", "PENDING_ELIGIBILITY", "ELIGIBLE", "AWAITING_REGISTRATION", "SCHEDULED",
        "NOTIFIED", "INSPECTING", "MINUTES_DRAFTING", "HANDED_OVER_WITH_DEFECTS", "HANDED_OVER", "REFUSED", "POSTPONED", "APPOINTMENT_CANCELLED"];
    private static readonly string[] HandoverItemStatus = ["PENDING_ELIGIBILITY", "NOT_ELIGIBLE", "ELIGIBLE", "AWAITING_REGISTRATION", "SCHEDULED",
        "NOTIFIED", "INSPECTING", "MINUTES_DRAFTING", "HANDED_OVER_WITH_DEFECTS", "HANDED_OVER", "REFUSED", "POSTPONED", "APPOINTMENT_CANCELLED", "WITHDRAWN"];
    private static readonly string[] EventType = ["QUEUED", "HOLD_CREATED", "BOOKED", "DEPOSITED", "CONTRACT_DRAFTING", "CONTRACT_SIGNED",
        "HANDED_OVER", "CERTIFIED", "COMPLETED", "EXPIRED", "RELEASED", "CANCELLED", "CONTRACT_TERMINATED", "SWAPPED_OUT"];
    private static readonly string[] TransactionStatus = ["QUEUED", "HOLD", "BOOKED", "DEPOSITED", "CONTRACT_DRAFTING", "CONTRACT_SIGNED",
        "HANDED_OVER", "CERTIFIED", "COMPLETED", "EXPIRED", "RELEASED", "CANCELLED", "TERMINATED", "SWAPPED_OUT"];
    private static readonly string[] Component = ["DEPOSIT", "PRINCIPAL", "MAINTENANCE_FEE", "CERTIFICATE_FEE", "LATE_INTEREST", "OTHER"];
    private static readonly string[] LeadStatus = ["NEW", "CONTACTING", "QUALIFIED", "UNQUALIFIED", "CONVERTED", "DUPLICATE", "LOST"];
    /// <summary>Tenant catalogue types (ADR-082) whose codes appear in dataset columns.</summary>
    private const string LeadSource = "CRM_LEAD_SOURCE", TicketCategory = "CS_TICKET_CATEGORY", LostReason = "CRM_LOST_REASON",
        UnqualifiedReason = "CRM_LEAD_UNQUALIFIED_REASON";
    private static readonly string[] TicketChannel = ["HOTLINE", "EMAIL", "ZALO", "WALK_IN", "PORTAL", "STAFF", "OTHER"];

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
            Dim("TransactionId", "Giao dịch", StudioType.Id),
            Dim("EventType", "Sự kiện", StudioType.Text, values: EventType),
            Dim("EventDate", "Ngày sự kiện", StudioType.Date), MonthOf("EventMonth", "Tháng sự kiện", "EventDate"),
            Rows("Số sự kiện"),
        ]) { DefaultDateColumn = "EventDate" },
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
        ]) { DefaultDateColumn = "SignedDate" },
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
        ]) { DefaultDateColumn = "DueDate" },
        new("RECEIPTS", "Tiền đã thu và phân bổ", "Mỗi dòng nguồn là một dòng phân bổ phiếu thu vào đợt (dòng đảo là số âm), theo ngày tiền về",
            "pay.receipt.view", "vw_CollectionReceipt",
        [
            Project, LegalEntity, Dim("TransactionId", "Giao dịch", StudioType.Id),
            Dim("Component", "Thành phần", StudioType.Text, values: Component),
            Dim("Method", "Cách phân bổ", StudioType.Text, values: ["DEPOSIT_SINGLE", "RULE", "MANUAL", "REVERSAL"]),
            Dim("ReceiptDate", "Ngày tiền về", StudioType.Date), MonthOf("ReceiptMonth", "Tháng tiền về", "ReceiptDate"),
            Measure("Amount", "Số tiền phân bổ"),
            Rows("Số dòng phân bổ"),
        ]) { DefaultDateColumn = "ReceiptDate" },
        new("LEADS", "Lead", "Mỗi dòng nguồn là một lead chưa xóa (không có tên, số điện thoại, email); lead chưa gắn dự án chỉ người được xem mọi dự án thấy",
            "crm.lead.view", "vw_Lead",
        [
            Project, LegalEntity,
            Dim("SourceChannel", "Nguồn", StudioType.Text) with { Catalogue = LeadSource },   // tenant catalogue (ADR-082): codes are open
            Dim("Status", "Trạng thái", StudioType.Text, values: LeadStatus),
            Dim("LostReasonCode", "Lý do mất", StudioType.Text) with { Catalogue = LostReason },   // ADR-088 (lead LOST; tenant codes are open)
            Dim("UnqualifiedReasonCode", "Lý do loại", StudioType.Text) with { Catalogue = UnqualifiedReason },   // ADR-096
            Measure("ReopenCount", "Số lần mở lại", StudioType.Number),
            new StudioColumn("ReopenedMoreThanTwice", "Mở lại trên 2 lần (1/0)", StudioType.Number, "CASE WHEN v.ReopenCount > 2 THEN 1 ELSE 0 END", true,
                [StudioAgg.Sum, StudioAgg.Avg]),
            Dim("AgencyPartnerId", "Đại lý", StudioType.Id),
            Dim("CreatedDate", "Ngày tạo", StudioType.Date), MonthOf("CreatedMonth", "Tháng tạo", "CreatedDate"),
            Rows("Số lead"),
        ]) { DefaultDateColumn = "CreatedDate" },

        // ------------------------------------------------------------------ slice 2 (ADR-078)
        new("CS_TICKETS", "Ticket chăm sóc khách hàng", "Mỗi dòng nguồn là một ticket CSKH chưa xóa (không có tên khách, nội dung); vi phạm SLA = quá hạn phản hồi hoặc xử lý (ticket còn mở so với hiện tại); ticket chưa gắn dự án chỉ người được xem mọi dự án thấy",
            "cs.ticket.view", "vw_Ticket",
        [
            Project, LegalEntity,
            Dim("Category", "Loại yêu cầu", StudioType.Text,
                values: ["INQUIRY", "PAYMENT", "CONTRACT", "DOCUMENT", "HANDOVER", "WARRANTY", "COMPLAINT", "MAINTENANCE", "OTHER"]),
            Dim("SubCategoryCode", "Phân loại chi tiết", StudioType.Text) with { Catalogue = TicketCategory },
            Dim("Priority", "Mức ưu tiên", StudioType.Text, values: ["LOW", "NORMAL", "HIGH", "URGENT"]),
            Dim("Channel", "Kênh tiếp nhận", StudioType.Text, values: TicketChannel),
            Dim("Status", "Trạng thái", StudioType.Text, values: ["NEW", "ASSIGNED", "IN_PROGRESS", "WAITING_CUSTOMER", "RESOLVED", "CLOSED", "CANCELLED"]),
            Flag("IsOpen", "Đang mở (1/0)"),
            Flag("SlaBreached", "Vi phạm SLA (1/0)"), Flag("ResponseBreached", "Quá hạn phản hồi (1/0)"), Flag("ResolutionBreached", "Quá hạn xử lý (1/0)"),
            Dim("CreatedDate", "Ngày tạo", StudioType.Date), Dim("ResolvedDate", "Ngày xử lý xong", StudioType.Date),
            Dim("ClosedDate", "Ngày đóng", StudioType.Date),
            Measure("ResolutionHours", "Số giờ xử lý", StudioType.Number), Measure("CustomerRating", "Điểm khách đánh giá (1–5)", StudioType.Number),
            Rows("Số ticket"),
        ]) { DefaultDateColumn = "CreatedDate" },
        new("RECEIVABLE_AGING", "Tuổi nợ phải thu", "Mỗi dòng nguồn là một đợt còn dư nợ của lịch thanh toán hiện hành, tính tuổi từ ngày đến hạn đến hôm nay (giờ Việt Nam) – ân hạn không dời mốc tuổi nợ; nhóm tuổi nợ theo cài đặt của doanh nghiệp (mặc định chưa đến hạn, 0–30, 31–60, 61–90, 91–180, trên 180 ngày)",
            "col.schedule.view", "vw_ReceivableAging",
        [
            Project, LegalEntity, Dim("TransactionId", "Giao dịch", StudioType.Id),
            Dim("Component", "Thành phần", StudioType.Text, values: Component),
            Dim("Status", "Trạng thái đợt", StudioType.Text, values: ["NOT_DUE", "DUE", "PARTIALLY_PAID", "OVERDUE"]),
            // Bucket SQL / codes come from the tenant's thresholds at resolve time (StudioAging, ADR-096); this is the recommended default.
            StudioAging.Column(StudioAging.DefaultThresholds),
            Flag("IsPastGrace", "Quá cả thời gian ân hạn (1/0)"), Flag("IsInGrace", "Quá hạn nhưng còn trong ân hạn (1/0)"),
            Dim("DueDate", "Ngày đến hạn", StudioType.Date),
            Measure("DaysPastDue", "Số ngày quá hạn", StudioType.Number),
            Measure("AmountDue", "Số phải thu"), Measure("AmountPaid", "Số đã thu"), Measure("OutstandingAmount", "Dư nợ"),
            Rows("Số đợt"),
        ]) { DefaultDateColumn = "DueDate" },
        new("PURCHASE_ORDERS", "Đơn mua hàng và cam kết", "Mỗi dòng nguồn là một dòng đơn mua (giá trước VAT); cam kết = đơn đã phát hành, chưa hủy; cam kết còn mở = giá trị đặt trừ phần đã thực hiện (đã nhận hàng hoặc có hóa đơn đã chấp nhận, lấy số lớn hơn) của đơn đang hiệu lực",
            "pur.request.view", "vw_PurchaseOrderLine",
        [
            Project, LegalEntity, Dim("OrderId", "Đơn mua", StudioType.Id), Dim("SupplierId", "Nhà cung cấp (mã)", StudioType.Id),
            Dim("SupplierName", "Nhà cung cấp", StudioType.Text),
            Dim("OrderStatus", "Trạng thái đơn", StudioType.Text, values: ["DRAFT", "ISSUED", "PARTIALLY_RECEIVED", "RECEIVED", "CLOSED", "CANCELLED"]),
            Dim("CostCode", "Mã chi phí", StudioType.Text),
            Flag("IsCommitted", "Đã cam kết (1/0)"),
            Dim("OrderDate", "Ngày đặt hàng", StudioType.Date), Dim("ExpectedDate", "Ngày giao dự kiến", StudioType.Date),
            Measure("OrderedAmount", "Giá trị đặt"), Measure("ReceivedAmount", "Giá trị đã nhận"),
            Measure("InvoicedAmount", "Hóa đơn đã chấp nhận (phân bổ theo dòng)"), Measure("RealizedAmount", "Đã thực hiện (nhận hàng / hóa đơn)"),
            Measure("OpenCommitmentAmount", "Cam kết còn mở"),
            Rows("Số dòng đơn"),
        ]) { DefaultDateColumn = "OrderDate" },
        new("BUDGET_COMMITMENT", "Ngân sách / Cam kết / Thực tế / Đã chi / Còn lại theo mã chi phí", "Một dòng nguồn cho mỗi dự án × mã chi phí, theo định nghĩa duy nhất của phân hệ Ngân sách (LD-020): ngân sách = phiên bản đã duyệt; cam kết = đơn mua và hợp đồng nhà thầu còn hiệu lực (đơn đã đóng chỉ tính phần đã nhận); thực tế = đã nghiệm thu / hóa đơn hợp lệ; đã chi = tiền đã chi (gồm thuế); còn lại = ngân sách − max(cam kết, thực tế) của mã chi phí",
            "bud.budget.view", "vw_BudgetCommitment",
        [
            Project, LegalEntity,
            Dim("CostCode", "Mã chi phí", StudioType.Text),
            Dim("SourceType", "Mã trong ngân sách", StudioType.Text, values: ["BUDGET", "COMMITMENT"]),
            Measure("BudgetAmount", "Ngân sách"), Measure("CommittedAmount", "Cam kết"), Measure("ActualAmount", "Thực tế"),
            Measure("PaidAmount", "Đã chi"), Measure("RemainingAmount", "Còn lại"),
            Measure("ReceivedAmount", "Đã nhận hàng / nghiệm thu"),
            Rows("Số dòng"),
        ]),
        new("HANDOVER_ITEMS", "Bàn giao căn", "Mỗi dòng nguồn là một lần bàn giao một căn: trạng thái, ngày dự kiến, ngày hẹn, ngày bàn giao thực tế (giờ Việt Nam)",
            "hdo.plan.view", "vw_HandoverItem",
        [
            Project, LegalEntity,
            Dim("Status", "Trạng thái", StudioType.Text, values: HandoverItemStatus),
            Dim("IsActive", "Đang hiệu lực", StudioType.Bool),
            Dim("PlannedDate", "Ngày dự kiến", StudioType.Date), Dim("AppointmentDate", "Ngày hẹn", StudioType.Date),
            Dim("HandedOverDate", "Ngày bàn giao thực tế", StudioType.Date),
            Measure("AttemptNo", "Lần bàn giao", StudioType.Number),
            Flag("HandedOverCount", "Đã bàn giao (1/0)"), Flag("LateCount", "Bàn giao trễ so với dự kiến (1/0)"),
            Rows("Số lần bàn giao"),
        ]) { DefaultDateColumn = "PlannedDate" },
        new("MARKETING_FUNNEL", "Chiến dịch marketing và phễu lead", "Dòng lead gắn chiến dịch (không gồm lead trùng) và dòng chi phí đã ghi nhận, theo dự án của chiến dịch; chi phí trên lead = chi phí ÷ số lead (chỉ số tính toán)",
            "mkt.campaign.view", "vw_CampaignFunnel",
        [
            Project, LegalEntity, Dim("CampaignId", "Chiến dịch (mã)", StudioType.Id), Dim("CampaignName", "Chiến dịch", StudioType.Text),
            Dim("Channel", "Kênh", StudioType.Text) with { Catalogue = LeadSource },   // tenant catalogue (ADR-082)
            Dim("CampaignStatus", "Trạng thái chiến dịch", StudioType.Text, values: ["DRAFT", "ACTIVE", "PAUSED", "ENDED", "CANCELLED"]),
            Dim("RowType", "Loại dòng", StudioType.Text, values: ["LEAD", "COST"]),
            Dim("LeadStatus", "Trạng thái lead", StudioType.Text, values: LeadStatus),
            Dim("ActivityDate", "Ngày (tạo lead / chi phí)", StudioType.Date),
            Flag("LeadCount", "Lead (1/0)"), Flag("QualifiedCount", "Lead đạt (1/0)"), Flag("ConvertedCount", "Lead chuyển đổi (1/0)"),
            Measure("CostAmount", "Chi phí"),
            Rows("Số dòng"),
        ]) { DefaultDateColumn = "ActivityDate" },
        new("AGENCY_SALES", "Bán hàng qua đại lý", "Doanh số kênh đại lý theo SỰ KIỆN trong kỳ (không theo trạng thái hiện tại): mỗi dòng nguồn là một lần giao dịch đạt mốc cọc / ký HĐMB (+1) hoặc một lần hủy / thanh lý giao dịch đã đạt mốc (−1, ghi vào kỳ hủy). Doanh số thuần = gộp − hủy; kỳ đã chốt không đổi khi khách hủy sau đó",
            "sal.transaction.view", "vw_AgencyTransaction",
        [
            Project, LegalEntity, Dim("SubdivisionId", "Phân khu", StudioType.Id),
            Dim("AgencyPartnerId", "Đại lý (mã)", StudioType.Id), Dim("PartnerName", "Đại lý", StudioType.Text),
            Dim("EventType", "Sự kiện", StudioType.Text, values: ["DEPOSITED", "CONTRACT_SIGNED", "CANCELLED"]),
            Dim("EventDate", "Ngày sự kiện", StudioType.Date), MonthOf("EventMonth", "Tháng sự kiện", "EventDate"),
            Dim("Status", "Trạng thái giao dịch hiện tại", StudioType.Text, values: TransactionStatus),
            Flag("IsActive", "Đang hiệu lực (1/0)"),
            Dim("CreatedDate", "Ngày tạo giao dịch", StudioType.Date),
            Flag("DepositedCount", "Cọc thuần (+1 / −1)"), Flag("SignedCount", "Ký HĐ thuần (+1 / −1)"),
            Flag("DepositGross", "Cọc gộp"), Flag("DepositCancelled", "Hủy sau cọc"),
            Flag("SignGross", "Ký HĐ gộp"), Flag("SignCancelled", "Hủy / thanh lý sau ký"),
            Rows("Số sự kiện"),
        ]) { DefaultDateColumn = "EventDate" },
        new("PROMOTIONS", "Khuyến mãi đã áp dụng", "Mỗi dòng nguồn là một khuyến mãi được giữ / xác nhận / trả trên báo giá của giao dịch (ADR-083)",
            "prop.salespolicy.view", "vw_PromotionUsage",
        [
            Project, LegalEntity, Dim("PolicyCode", "Chính sách", StudioType.Text), Dim("TransactionId", "Giao dịch", StudioType.Id),
            Dim("Effect", "Loại tác động", StudioType.Text, values: ["PRICE_REDUCTION", "NON_PRICE_BENEFIT"]),
            Dim("BenefitKind", "Loại ưu đãi", StudioType.Text, values: ["", "GIFT", "INTEREST_SUPPORT", "MANAGEMENT_FEE_WAIVER", "OTHER"]),
            Dim("Status", "Trạng thái suất", StudioType.Text, values: ["RESERVED", "CONFIRMED", "RELEASED"]),
            Dim("ReservedDate", "Ngày giữ suất", StudioType.Date), MonthOf("ReservedMonth", "Tháng giữ suất", "ReservedDate"),
            Measure("DiscountAmount", "Chiết khấu"), Measure("BenefitAmount", "Giá trị ưu đãi ngoài giá"),
            Flag("ConfirmedCount", "Đã xác nhận (1/0)"), Flag("CountsInQuota", "Đang tính vào suất (1/0)"),
            Rows("Số dòng"),
        ]) { DefaultDateColumn = "ReservedDate" },

        // ------------------------------------------------------------------ ADR-084
        new("COMMISSION_LINES", "Dòng hoa hồng đại lý", "Mỗi dòng nguồn là một dòng hoa hồng (ADR-076): đại lý, dự án, căn, giai đoạn, trạng thái, số tiền chưa gồm VAT, ngày đủ điều kiện, kỳ thưởng, bảng kê; dòng thưởng / điều chỉnh tay chưa gắn dự án chỉ người được xem mọi dự án thấy. Không tính thuế, không ghi sổ",
            "agy.commission.view", "vw_CommissionLine",
        [
            Project, LegalEntity, Dim("PartnerId", "Đại lý (mã)", StudioType.Id), Dim("PartnerName", "Đại lý", StudioType.Text),
            Dim("PropertyId", "Căn (mã)", StudioType.Id), Dim("PropertyCode", "Căn", StudioType.Text),
            Dim("TransactionNo", "Số giao dịch", StudioType.Text),
            Dim("LineType", "Loại dòng", StudioType.Text, values: ["STAGE", "ADJUSTMENT", "BONUS", "CLAWBACK", "MANUAL"]),
            Dim("StageKey", "Giai đoạn (DEPOSIT_PAID, CONTRACT_SIGNED, PAID_PCT_x, HANDOVER_COMPLETED)", StudioType.Text),
            Dim("Status", "Trạng thái", StudioType.Text, values: ["PENDING", "EARNED", "IN_STATEMENT", "PAID", "REVERSED"]),
            Dim("PeriodKey", "Kỳ thưởng / bậc", StudioType.Text),
            Dim("EarnedDate", "Ngày đủ điều kiện", StudioType.Date), MonthOf("EarnedMonth", "Tháng đủ điều kiện", "EarnedDate"),
            Dim("StatementNo", "Bảng kê", StudioType.Text),
            Measure("Amount", "Hoa hồng (chưa VAT)"), Measure("BaseAmount", "Cơ sở tính"),
            Rows("Số dòng hoa hồng"),
        ]) { DefaultDateColumn = "EarnedDate" },
    ];

    public static StudioDataset? Find(string? code) =>
        code is null ? null : Datasets.FirstOrDefault(d => string.Equals(d.Code, code.Trim(), StringComparison.OrdinalIgnoreCase));
}
