using LandBase.Platform.Formulas.Engine;

namespace LandBase.Platform.Formulas;

/// <summary>Business groups of formulas (ADR-091). A group is a label for finding formulas and the workflow variant (each group may have its own
/// approval chain); it never implies a calculation.</summary>
public static class FormulaGroups
{
    public const string PriceByPaymentMethod = "PRICE_BY_PAYMENT_METHOD";

    public static readonly IReadOnlyList<(string Code, string Name)> All =
    [
        ("LAND_USE_FEE", "Tiền sử dụng đất"),
        ("LAND_RENT", "Tiền thuê đất"),
        ("LAND_PRICE", "Giá đất cụ thể"),
        ("DEDUCTION_EXEMPTION", "Khoản được khấu trừ, miễn giảm"),
        ("VAT", "Thuế giá trị gia tăng"),
        ("CIT", "Thuế thu nhập doanh nghiệp"),
        ("FEES_CHARGES", "Phí, lệ phí"),
        ("TOTAL_INVESTMENT", "Tổng mức đầu tư"),
        ("COST_ALLOCATION", "Phân bổ chi phí đất và chi phí đầu tư"),
        ("UNIT_COST", "Giá vốn từng sản phẩm"),
        ("SELLING_PRICE", "Giá bán bất động sản"),
        ("SALES_DISCOUNT", "Chiết khấu theo chính sách bán hàng"),
        (PriceByPaymentMethod, "Giá theo phương thức thanh toán"),
        ("PROFIT_MARGIN", "Lợi nhuận và biên lợi nhuận"),
        ("OTHER", "Khác"),
    ];

    public static IReadOnlyList<string> Codes { get; } = All.Select(g => g.Code).ToList();
    public static bool IsValid(string? code) => code is not null && All.Any(g => g.Code == code);
}

public sealed record SampleVariable(string Code, string Name, string DataType, string? Unit, string? SystemFieldKey = null);

/// <summary>
/// "Mẫu tham khảo": illustrations the business owner gave. They are NOT legal rules: copying one creates a DRAFT (never approved, never active)
/// that a person must check against the law and the actual records before submitting. Nothing here is seeded into any tenant.
/// </summary>
public sealed record FormulaSample(string Code, string Name, string GroupCode, string ResultType, string? Unit, string Expression, string Note,
    IReadOnlyList<SampleVariable> Variables);

public static class FormulaSamples
{
    public const string Disclaimer =
        "Ví dụ minh họa – không phải quy định pháp lý, không mặc định áp dụng. Phải đối chiếu văn bản pháp luật hiện hành và hồ sơ thực tế trước khi trình duyệt.";

    public static readonly IReadOnlyList<FormulaSample> All =
    [
        new("TSDD", "Tiền sử dụng đất (minh họa)", "LAND_USE_FEE", "DECIMAL", "VND",
            "DIEN_TICH * GIA_DAT * TY_LE_TINH - KHOAN_DUOC_KHAU_TRU - MUC_MIEN_GIAM",
            "Minh họa cấu trúc; tỷ lệ tính, khoản được khấu trừ và mức miễn giảm phải theo quyết định / văn bản của cơ quan có thẩm quyền.",
            [new("DIEN_TICH", "Diện tích", "DECIMAL", "m2"), new("GIA_DAT", "Giá đất", "DECIMAL", "VND/m2"), new("TY_LE_TINH", "Tỷ lệ tính", "DECIMAL", "tỷ lệ"),
             new("KHOAN_DUOC_KHAU_TRU", "Khoản được khấu trừ", "DECIMAL", "VND"), new("MUC_MIEN_GIAM", "Mức miễn giảm", "DECIMAL", "VND")]),
        new("VAT_BDS", "Thuế GTGT bán bất động sản (minh họa)", "VAT", "DECIMAL", "VND",
            "(GIA_BAN - GIA_DAT_DUOC_TRU) * THUE_SUAT",
            "Giá đất được trừ phải xác định theo Điều 8 Nghị định 181/2025/NĐ-CP và hồ sơ thực tế – không mặc nhiên bằng tiền sử dụng đất đã phân bổ. " +
            "Thuế suất là biến do doanh nghiệp nhập, hệ thống không đặt sẵn. Ví dụ: (3 tỷ − 600 triệu) × 10% = 240 triệu; tổng 3,24 tỷ.",
            [new("GIA_BAN", "Giá bán chưa thuế", "DECIMAL", "VND"), new("GIA_DAT_DUOC_TRU", "Giá đất được trừ", "DECIMAL", "VND"),
             new("THUE_SUAT", "Thuế suất (vd. 10% nhập 0.1)", "DECIMAL", "tỷ lệ")]),
        new("GIA_BAN_THEO_BIEN", "Giá bán theo biên lợi nhuận (minh họa)", "SELLING_PRICE", "DECIMAL", "VND",
            "GIA_VON / (1 - BIEN_LOI_NHUAN)",
            "Minh họa; biên lợi nhuận = 1 sẽ báo lỗi chia cho 0.",
            [new("GIA_VON", "Giá vốn", "DECIMAL", "VND"), new("BIEN_LOI_NHUAN", "Biên lợi nhuận (vd. 20% nhập 0.2)", "DECIMAL", "tỷ lệ")]),
        new("GIA_THEO_PTTT", "Giá theo phương thức thanh toán (minh họa)", FormulaGroups.PriceByPaymentMethod, "DECIMAL", "VND",
            "ROUND(GIA_NIEM_YET * (1 - IF(LOAI_PTTT = \"FAST\", TY_LE_CK_PTTT, 0)), -3)",
            "Minh họa cách định giá lại khi đổi phương thức thanh toán; tỷ lệ chiết khấu theo phương thức do doanh nghiệp tự quyết định.",
            [new("GIA_NIEM_YET", "Giá niêm yết chưa VAT (bảng giá đang áp dụng)", "DECIMAL", "VND", "PROPERTY.LIST_PRICE_EX_VAT"),
             new("LOAI_PTTT", "Loại phương thức thanh toán", "STRING", null, "PAYMENT_PLAN.PLAN_TYPE"),
             new("TY_LE_CK_PTTT", "Tỷ lệ chiết khấu theo phương thức", "DECIMAL", "tỷ lệ")]),
    ];
}

/// <summary>Names that cannot be variable or formula codes (keywords, built-in functions and variables).</summary>
public static class FormulaNames
{
    public static bool IsReserved(string code) =>
        FormulaParser.Keywords.Contains(code) || FormulaFunctions.ByName.ContainsKey(code) || code == TypeEnvironment.AsOfDate;

    public static bool IsValidCode(string? code) =>
        code is not null && System.Text.RegularExpressions.Regex.IsMatch(code, "^[A-Z][A-Z0-9_]{1,49}$");
}
