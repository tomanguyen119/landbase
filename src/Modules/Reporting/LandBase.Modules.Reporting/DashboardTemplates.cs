using System.Text.Json;

namespace LandBase.Modules.Reporting;

/// <summary>
/// Code-defined dashboard templates (ADR-077) over the Report Studio datasets that exist today. "Tạo từ mẫu" copies the widgets whose dataset the
/// caller may read into a new PRIVATE dashboard of the caller; each widget is validated like a hand-made one. No figure is pre-computed here.
/// </summary>
internal static class DashboardTemplates
{
    internal sealed record Widget(string Title, string Type, StudioQueryRequest Query, string Visual, int X, int Y, int W, int H);
    internal sealed record Template(string Code, string Name, string Description, Widget[] Widgets);

    private static JsonElement V(object o) => JsonSerializer.SerializeToElement(o);
    private static StudioFilter F(string column, string op, object value) => new(column, op, V(value));
    private static StudioMeasure Count => new("Id", "count");
    private static StudioMeasure Sum(string column) => new(column, "sum");

    private static StudioQueryRequest Q(string dataset, string[] dims, StudioMeasure[] measures, StudioFilter[]? filters = null,
        StudioSort[]? sort = null, int limit = 1000) => new(dataset, dims, measures, filters ?? [], sort ?? [], limit);

    private static readonly Template[] All =
    [
        new("SALES", "Kinh doanh", "Giữ chỗ, đặt cọc, ký hợp đồng và giá trị hợp đồng theo tháng, theo kênh bán", [
            new("Đặt cọc theo tháng", "KPI", Q("SALES_EVENTS", ["EventMonth"], [Count], [F("EventType", "eq", "DEPOSITED")]),
                """{"goodWhen":"UP"}""", 0, 0, 3, 2),
            new("Giá trị HĐ đã ký theo tháng", "KPI", Q("CONTRACTS", ["SignedMonth"], [Sum("ContractValueIncVat")], [F("Status", "in", new[] { "SIGNED", "LIQUIDATED" })]),
                """{"goodWhen":"UP"}""", 3, 0, 3, 2),
            new("Hợp đồng đã ký", "KPI", Q("CONTRACTS", ["SignedMonth"], [Count], [F("Status", "in", new[] { "SIGNED", "LIQUIDATED" })]),
                """{"goodWhen":"UP"}""", 6, 0, 3, 2),
            new("Giao dịch bị hủy", "KPI", Q("SALES_EVENTS", ["EventMonth"], [Count], [F("EventType", "in", new[] { "CANCELLED", "CONTRACT_TERMINATED" })]),
                """{"goodWhen":"DOWN"}""", 9, 0, 3, 2),
            new("Sự kiện bán hàng theo tháng", "BAR", Q("SALES_EVENTS", ["EventMonth", "EventType"], [Count],
                [F("EventType", "in", new[] { "HOLD_CREATED", "DEPOSITED", "CONTRACT_SIGNED" })]),
                """{"x":"EventMonth","series":"EventType","stacked":false}""", 0, 2, 8, 4),
            new("Đặt cọc theo kênh bán", "PIE", Q("SALES_EVENTS", ["SalesChannel"], [Count], [F("EventType", "eq", "DEPOSITED")]),
                """{"donut":true}""", 8, 2, 4, 4),
            new("Giá trị HĐ ký theo tháng", "LINE", Q("CONTRACTS", ["SignedMonth"], [Sum("ContractValueIncVat")], [F("Status", "in", new[] { "SIGNED", "LIQUIDATED" })]),
                """{"area":true}""", 0, 6, 12, 4),
        ]),
        new("COLLECTION", "Thu tiền & công nợ", "Tiền về theo tháng, dư nợ theo hạn và theo thành phần, đợt quá hạn theo dự án", [
            new("Tiền về theo tháng", "KPI", Q("RECEIPTS", ["ReceiptMonth"], [Sum("Amount")]), """{"goodWhen":"UP"}""", 0, 0, 4, 2),
            new("Dư nợ", "KPI", Q("INSTALLMENTS", [], [Sum("OutstandingAmount")]), """{"goodWhen":"DOWN"}""", 4, 0, 4, 2),
            new("Dư nợ quá hạn", "KPI", Q("INSTALLMENTS", [], [Sum("OutstandingAmount")], [F("Status", "eq", "OVERDUE")]),
                """{"goodWhen":"DOWN"}""", 8, 0, 4, 2),
            new("Tiền về theo tháng", "LINE", Q("RECEIPTS", ["ReceiptMonth"], [Sum("Amount")]), """{"area":true}""", 0, 2, 8, 4),
            new("Dư nợ theo thành phần", "PIE", Q("INSTALLMENTS", ["Component"], [Sum("OutstandingAmount")]), """{"donut":true}""", 8, 2, 4, 4),
            new("Phải thu và đã thu theo tháng đến hạn", "BAR", Q("INSTALLMENTS", ["DueMonth"], [Sum("AmountDue"), Sum("AmountPaid")]),
                """{"x":"DueMonth"}""", 0, 6, 8, 4),
            new("Đợt quá hạn theo dự án", "TABLE", Q("INSTALLMENTS", ["ProjectId"], [Count, Sum("OutstandingAmount")], [F("Status", "eq", "OVERDUE")],
                [new StudioSort("sum_OutstandingAmount", "desc")], 50), "{}", 8, 6, 4, 4),
        ]),
        new("INVENTORY", "Kho căn", "Số sản phẩm theo trạng thái bán, theo dự án và theo trạng thái bàn giao", [
            new("Tổng sản phẩm", "KPI", Q("INVENTORY", [], [Count]), "{}", 0, 0, 3, 2),
            new("Đang mở bán", "KPI", Q("INVENTORY", [], [Count], [F("SalesStatus", "eq", "AVAILABLE")]), "{}", 3, 0, 3, 2),
            new("Đã đặt cọc", "KPI", Q("INVENTORY", [], [Count], [F("SalesStatus", "eq", "DEPOSITED")]), "{}", 6, 0, 3, 2),
            new("Đã ký hợp đồng", "KPI", Q("INVENTORY", [], [Count], [F("SalesStatus", "eq", "CONTRACT_SIGNED")]), "{}", 9, 0, 3, 2),
            new("Trạng thái bán", "PIE", Q("INVENTORY", ["SalesStatus"], [Count]), """{"donut":true}""", 0, 2, 4, 4),
            new("Sản phẩm theo dự án và trạng thái", "BAR", Q("INVENTORY", ["ProjectId", "SalesStatus"], [Count]),
                """{"x":"ProjectId","series":"SalesStatus","stacked":true,"orientation":"HORIZONTAL"}""", 4, 2, 8, 4),
            new("Trạng thái bàn giao", "TABLE", Q("INVENTORY", ["ProjectId", "HandoverStatus"], [Count]), "{}", 0, 6, 12, 4),
        ]),
        new("MARKETING", "Marketing & lead", "Lead mới theo tháng, theo nguồn và theo trạng thái xử lý", [
            new("Lead mới theo tháng", "KPI", Q("LEADS", ["CreatedMonth"], [Count]), """{"goodWhen":"UP"}""", 0, 0, 4, 2),
            new("Lead đã chuyển đổi", "KPI", Q("LEADS", ["CreatedMonth"], [Count], [F("Status", "eq", "CONVERTED")]), """{"goodWhen":"UP"}""", 4, 0, 4, 2),
            new("Lead không đạt", "KPI", Q("LEADS", ["CreatedMonth"], [Count], [F("Status", "in", new[] { "UNQUALIFIED", "LOST" })]),
                """{"goodWhen":"DOWN"}""", 8, 0, 4, 2),
            new("Lead theo tháng và nguồn", "BAR", Q("LEADS", ["CreatedMonth", "SourceChannel"], [Count]),
                """{"x":"CreatedMonth","series":"SourceChannel","stacked":true}""", 0, 2, 8, 4),
            new("Trạng thái lead", "PIE", Q("LEADS", ["Status"], [Count]), """{"donut":true}""", 8, 2, 4, 4),
            new("Lead theo nguồn", "BAR", Q("LEADS", ["SourceChannel"], [Count], sort: [new StudioSort("count_Id", "desc")]),
                """{"orientation":"HORIZONTAL"}""", 0, 6, 12, 4),
        ]),
    ];

    public static IReadOnlyList<Template> List => All;
    public static Template? Find(string? code) =>
        code is null ? null : All.FirstOrDefault(t => string.Equals(t.Code, code.Trim(), StringComparison.OrdinalIgnoreCase));
}
