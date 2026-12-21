using LandBase.Platform.Abstractions;

namespace LandBase.Platform.Rules.Engine;

/// <summary>
/// The extension points of LD-060 phase 1, declared with descriptive metadata only. Sales calls SAL.HOLD.CREATE, SAL.DEPOSIT.CREATE and
/// SAL.DISCOUNT.APPLY (ADR-124, SalesRuleGate); Contract, Finance, Budget are phase 2: until a module calls <see cref="IRuleEngine.EvaluateAsync"/>,
/// a configured rule set has no effect on that module. Owner module codes follow 01-ARCHITECTURE (M09 Sales, M11 Contract, M17 Accounting, M18 Budget).
/// </summary>
public static class ExtensionPointCatalog
{
    private static ExtensionPointField F(string code, string type, string label, bool required = false) => new(code, type, label, required);

    private static readonly ExtensionPointField ProjectCode = F("PROJECT_CODE", "STRING", "Mã dự án");
    private static readonly ExtensionPointField PropertyTypeCode = F("PROPERTY_TYPE_CODE", "STRING", "Mã loại sản phẩm");
    private static readonly ExtensionPointField Price = F("PRICE", "DECIMAL", "Giá niêm yết chưa VAT (VND)");

    public static readonly IReadOnlyList<ExtensionPointDefinition> All =
    [
        new("SAL.HOLD.CREATE", "M09", "SALES", "Tạo giữ chỗ",
            "Trước khi tạo giữ chỗ một sản phẩm (sau các kiểm tra lõi: cổng bán, trạng thái căn, SAL_HOLD_POLICY).",
            [Price, ProjectCode, PropertyTypeCode, F("ACTIVE_HOLDS_OF_SELLER", "INTEGER", "Số giữ chỗ đang hiệu lực của người bán"),
             F("CHANNEL", "STRING", "Kênh bán (DIRECT, AGENCY…)")],
            FailClosedWorkflowCode: "SAL_HOLD"),
        new("SAL.DEPOSIT.CREATE", "M09", "SALES", "Tạo đặt cọc",
            "Trước khi lập phiếu đặt cọc (sau trần cọc theo luật và SAL_DEPOSIT_POLICY).",
            [F("AMOUNT", "DECIMAL", "Số tiền cọc (VND)", required: true), Price, F("AMOUNT_PCT_OF_PRICE", "DECIMAL", "Tỷ lệ cọc trên giá niêm yết chưa VAT (%)"),
             ProjectCode, PropertyTypeCode, F("PAYMENT_METHOD", "STRING", "Hình thức nộp cọc")],
            FailClosedWorkflowCode: "SAL_DEPOSIT"),
        new("SAL.DISCOUNT.APPLY", "M09", "SALES", "Áp dụng chiết khấu",
            "Trước khi áp chiết khấu vào báo giá / giao dịch (sau SAL_DISCOUNT_APPROVAL).",
            [F("DISCOUNT_PCT", "DECIMAL", "Chiết khấu (% trên giá niêm yết)", required: true), F("DISCOUNT_AMOUNT", "DECIMAL", "Số tiền chiết khấu (VND)"),
             Price, F("POLICY_CODE", "STRING", "Mã chính sách bán hàng"), ProjectCode, PropertyTypeCode],
            FailClosedWorkflowCode: "SAL_DISCOUNT"),
        new("CTR.CONTRACT.SUBMIT", "M11", "SALES", "Trình ký hợp đồng",
            "Trước khi trình duyệt / trình ký hợp đồng mua bán (giai đoạn 2).",
            [F("CONTRACT_VALUE", "DECIMAL", "Giá trị hợp đồng (VND)", required: true), F("CONTRACT_TYPE", "STRING", "Loại hợp đồng"),
             F("HAS_NONSTANDARD_TERMS", "BOOLEAN", "Có điều khoản khác mẫu"), F("DISCOUNT_PCT", "DECIMAL", "Tổng chiết khấu (%)"), ProjectCode],
            FailClosedWorkflowCode: "CTR_CONTRACT"),
        new("FIN.PAYMENT.REQUEST", "M17", "ACCOUNTING", "Đề nghị thanh toán",
            "Trước khi trình đề nghị thanh toán / chi (giai đoạn 2).",
            [F("AMOUNT", "DECIMAL", "Số tiền đề nghị (VND)", required: true), F("PAYEE_TYPE", "STRING", "Loại người nhận (VENDOR, EMPLOYEE…)"),
             F("BUDGET_REMAINING", "DECIMAL", "Ngân sách còn lại (VND)"), F("DUE_DATE", "DATE", "Hạn thanh toán"), ProjectCode],
            FailClosedWorkflowCode: "FIN_PAYMENT_REQUEST"),
        new("BUD.OVERRUN", "M18", "ACCOUNTING", "Vượt ngân sách",
            "Khi một khoản cam kết / chi làm vượt ngân sách được duyệt (giai đoạn 2).",
            [F("BUDGET_AMOUNT", "DECIMAL", "Ngân sách được duyệt (VND)"), F("COMMITTED_AMOUNT", "DECIMAL", "Đã cam kết (VND)"),
             F("REQUEST_AMOUNT", "DECIMAL", "Số tiền yêu cầu (VND)", required: true), F("OVERRUN_PCT", "DECIMAL", "Tỷ lệ vượt (%)"),
             F("BUDGET_LINE_CODE", "STRING", "Mã khoản mục ngân sách"), ProjectCode],
            FailClosedWorkflowCode: "BUD_OVERRUN"),
    ];

    public static void Register(IExtensionPointRegistry registry)
    {
        foreach (var p in All) registry.AddExtensionPoint(p);
    }
}
