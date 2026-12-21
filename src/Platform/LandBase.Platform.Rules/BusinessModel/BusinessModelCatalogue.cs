namespace LandBase.Platform.Rules.BusinessModel;

/// <summary>A business module the menu can show or hide (key = ModuleKey of web/src/platform/processes/types.ts).</summary>
public sealed record BusinessModuleDef(string Key, string Name, string MenuGroup, string Description, bool IsCore, IReadOnlyList<string> DependsOn,
    IReadOnlyList<string> Workflows, IReadOnlyList<string> Dashboards, IReadOnlyList<string> Reports);

/// <summary>A role template of 05-AUTHORIZATION §8 (a suggestion only – the tenant creates roles itself in the role screen).</summary>
public sealed record RoleTemplateDef(string Code, string Name, string Department);

/// <summary>An enterprise type (business model) with what it needs (required), what usually helps (recommended), the role templates it
/// usually staffs and the known gaps – real-practice needs LandCore does not cover yet (shown honestly, never faked).</summary>
public sealed record EnterpriseTypeDef(string Code, string Name, string Description, IReadOnlyList<string> Required, IReadOnlyList<string> Recommended,
    IReadOnlyList<string> Roles, IReadOnlyList<string> Gaps);

/// <summary>
/// Enterprise business configuration catalogue (ADR-112). Versioned in code, identical for every tenant: it describes business models in general,
/// never one company. Codes only reference what exists: module keys of the web process catalogue, workflow document types registered by modules,
/// dashboard templates (DashboardTemplates) and Report Studio datasets (StudioCatalogue), role templates of 05 §8. A vitest compares the module
/// keys with the web list; an integration test compares workflow / report codes with the running system.
/// </summary>
public static class BusinessModelCatalogue
{
    /// <summary>Bump when the content changes; every stored change records the version it was made with.</summary>
    public const string Version = "BMC-2026.12.1";

    private static BusinessModuleDef M(string key, string name, string group, string description, string[]? dependsOn = null, string[]? workflows = null,
        string[]? dashboards = null, string[]? reports = null, bool core = false) =>
        new(key, name, group, description, core, dependsOn ?? [], workflows ?? [], dashboards ?? [], reports ?? []);

    public static readonly IReadOnlyList<BusinessModuleDef> Modules =
    [
        M("land", "Đất đai", "Đất đai & đầu tư", "Sổ thửa đất, giấy chứng nhận, xác minh pháp lý thửa đất."),
        M("investment", "Đầu tư dự án", "Đất đai & đầu tư", "Hồ sơ cơ hội / phương án đầu tư, phân tích hiệu quả, duyệt đầu tư.",
            workflows: ["INVESTMENT_CASE"]),
        M("legal", "Pháp lý & cổng mở bán", "Pháp lý", "Văn bản pháp lý dự án, điều kiện mở bán (Sales Gate).", workflows: ["SALES_GATE"]),
        M("project", "Dự án", "Dự án & sản phẩm", "Dự án, giai đoạn, phân khu, thành viên dự án."),
        M("property", "Sản phẩm & bảng hàng", "Dự án & sản phẩm", "Quỹ sản phẩm, trạng thái đa chiều, bảng hàng.", ["project"],
            dashboards: ["INVENTORY"], reports: ["INVENTORY"]),
        M("pricing", "Giá, chính sách, lịch thanh toán", "Dự án & sản phẩm", "Bảng giá có duyệt, chính sách bán hàng, khuyến mãi, mẫu lịch thanh toán.",
            ["property"], ["PRICE_LIST", "SALES_POLICY", "PAYMENT_PLAN_TEMPLATE"]),
        M("marketing", "Marketing", "Khách hàng & giao dịch", "Chiến dịch, chi phí, lead theo chiến dịch.", ["crm"],
            dashboards: ["MARKETING"], reports: ["MARKETING_FUNNEL"]),
        M("crm", "Khách hàng (CRM)", "Khách hàng & giao dịch", "Khách hàng, lead, cơ hội, hoạt động chăm sóc, nghi trùng.", reports: ["LEADS"]),
        M("sales", "Bán hàng", "Khách hàng & giao dịch", "Giữ chỗ, báo giá, đặt cọc, hủy, đổi căn.", ["property", "pricing", "crm", "legal"],
            ["QUOTATION_DISCOUNT", "TRANSACTION_CANCEL", "UNIT_SWAP"], ["SALES"], ["SALES_EVENTS", "PROMOTIONS"]),
        M("agency", "Đại lý & hoa hồng", "Khách hàng & giao dịch", "Đối tác phân phối, hợp đồng phân phối, phân giỏ hàng, hoa hồng.", ["sales"],
            ["AGENCY_CONTRACT", "AGENCY_COMMISSION_POLICY", "AGENCY_COMMISSION_STATEMENT"], reports: ["AGENCY_SALES", "COMMISSION_LINES"]),
        M("contract", "Hợp đồng", "Hợp đồng & công nợ", "Mẫu hợp đồng, hợp đồng mua bán, đổi phương thức thanh toán.", ["sales"],
            ["SALE_CONTRACT", "CONTRACT_TEMPLATE", "DOC_TEMPLATE", "PAYMENT_METHOD_CHANGE"], reports: ["CONTRACTS"]),
        M("collection", "Thu tiền & công nợ phải thu", "Hợp đồng & công nợ", "Lịch thanh toán, phiếu thu, phân bổ, nhắc nợ, phạt chậm trả.", ["sales"],
            ["LATE_PENALTY_POLICY"], ["COLLECTION"], ["INSTALLMENTS", "RECEIPTS", "RECEIVABLE_AGING"]),
        M("handover", "Bàn giao & bảo hành", "Bàn giao & CSKH", "Kế hoạch bàn giao, đủ điều kiện, kiểm tra hiện trạng, biên bản, lỗi, bảo hành.",
            ["contract"], ["HANDOVER_PLAN"], reports: ["HANDOVER_ITEMS"]),
        M("customer-service", "Chăm sóc khách hàng", "Bàn giao & CSKH", "Yêu cầu / khiếu nại của khách, SLA.", ["crm"], reports: ["CS_TICKETS"]),
        M("documents", "Tài liệu", "Tài liệu & báo cáo", "Kho tài liệu có phiên bản, chia sẻ có hạn.", core: true),
        M("reporting", "Báo cáo & dashboard", "Tài liệu & báo cáo", "Report Studio, dashboard động, kế hoạch – chỉ tiêu.",
            workflows: ["TARGET_PLAN"]),
        M("ai", "Trợ lý AI", "AI", "Trợ lý chỉ đọc và gợi ý theo đúng quyền người dùng.", workflows: ["AI_DATA_POLICY"]),
        M("construction", "Thi công", "Thi công & mua sắm", "Mốc tiến độ thi công, xác nhận người thứ hai, đợt thu theo tiến độ.", ["project"]),
        M("procurement", "Mua sắm & nhà cung cấp", "Thi công & mua sắm", "Nhà cung cấp, đề nghị mua, đơn mua, nhận hàng, hóa đơn.", ["project"],
            ["PURCHASE_REQUEST"], reports: ["PURCHASE_ORDERS"]),
        M("accounting", "Kế toán sổ cái", "Tài chính & kế toán", "Hệ thống tài khoản, kỳ kế toán, bút toán, hạch toán tự động, cân đối thử."),
        M("finance", "Tài chính – tiền", "Tài chính & kế toán", "Công nợ phải trả, đề nghị thanh toán, quỹ / ngân hàng, hoàn tiền, dòng tiền.",
            ["accounting"], ["PAYMENT_REQUEST", "CUSTOMER_REFUND"]),
        M("budget", "Ngân sách dự án", "Tài chính & kế toán", "Ngân sách theo phiên bản và mã chi phí, so với cam kết.", ["project"], ["BUDGET"],
            reports: ["BUDGET_COMMITMENT"]),
        M("asset", "Tài sản", "Tài chính & kế toán", "Sổ tài sản, điều chuyển, khấu hao, thanh lý.", workflows: ["ASSET_DISPOSAL"]),
        M("hr", "Tổ chức – nhân sự", "Quản trị", "Phòng ban, chức danh, quản lý trực tiếp (nguồn người duyệt theo tổ chức)."),
        M("workflow", "Phê duyệt", "Tổng quan", "Hộp duyệt, ủy quyền duyệt, định nghĩa chuỗi duyệt.", core: true),
        M("admin", "Quản trị hệ thống", "Quản trị", "Người dùng, vai trò, pháp nhân, quy tắc, danh mục, công thức, nhật ký.",
            workflows: ["ROLE_ASSIGNMENT", "BUSINESS_RULE"], core: true),
        M("gis", "Bản đồ", "Tổng quan", "Bản đồ thửa đất, dự án, sản phẩm."),
        M("portals", "Cổng khách hàng / đại lý / nhà cung cấp", "Cổng bên ngoài", "Cổng tự phục vụ cho người ngoài doanh nghiệp (không có menu nội bộ)."),
    ];

    public static readonly IReadOnlyList<RoleTemplateDef> RoleTemplates =
    [
        new("CEO", "Chủ tịch / Tổng giám đốc", "Ban điều hành"),
        new("CFO", "Giám đốc tài chính", "Tài chính – kế toán"),
        new("CHIEF_ACCOUNTANT", "Kế toán trưởng", "Tài chính – kế toán"),
        new("ACCOUNTANT", "Kế toán", "Tài chính – kế toán"),
        new("CASHIER", "Thủ quỹ", "Tài chính – kế toán"),
        new("INVESTMENT_DIRECTOR", "Giám đốc đầu tư", "Đầu tư – phát triển dự án"),
        new("INVESTMENT_ANALYST", "Chuyên viên đầu tư", "Đầu tư – phát triển dự án"),
        new("LEGAL", "Pháp chế", "Pháp lý"),
        new("PROJECT_DIRECTOR", "Giám đốc dự án", "Quản lý dự án – thi công"),
        new("SITE_ENGINEER", "Kỹ sư giám sát", "Quản lý dự án – thi công"),
        new("SALES_DIRECTOR", "Giám đốc kinh doanh / giám đốc sàn", "Kinh doanh"),
        new("SALES_LEAD", "Trưởng nhóm kinh doanh", "Kinh doanh"),
        new("SALES", "Nhân viên kinh doanh", "Kinh doanh"),
        new("SALES_ADMIN", "Sale Admin", "Kinh doanh"),
        new("MARKETING", "Marketing", "Marketing"),
        new("CUSTOMER_CARE", "Chăm sóc khách hàng", "CSKH – bàn giao"),
        new("HANDOVER_MANAGER", "Trưởng bộ phận bàn giao", "CSKH – bàn giao"),
        new("HANDOVER_STAFF", "Cán bộ bàn giao", "CSKH – bàn giao"),
        new("TECHNICIAN", "Kỹ thuật viên", "CSKH – bàn giao"),
        new("INTERNAL_CONTROL", "Kiểm soát nội bộ", "Ban điều hành"),
        new("SYSTEM_ADMIN", "Quản trị hệ thống", "Quản trị"),
    ];

    private static readonly string[] Common = ["reporting", "hr", "ai"];

    public static readonly IReadOnlyList<EnterpriseTypeDef> EnterpriseTypes =
    [
        new("DEVELOPER", "Chủ đầu tư dự án bất động sản",
            "Sở hữu dự án, chịu trách nhiệm pháp lý, đầu tư, xây dựng, bán / cho thuê mua, thu tiền theo tiến độ, bàn giao và bảo hành.",
            ["legal", "project", "property", "pricing", "crm", "sales", "contract", "collection", "accounting", "finance"],
            ["land", "investment", "marketing", "agency", "handover", "customer-service", "budget", "procurement", "construction", "asset", "gis",
             "portals", .. Common],
            ["CEO", "CFO", "CHIEF_ACCOUNTANT", "ACCOUNTANT", "CASHIER", "INVESTMENT_DIRECTOR", "LEGAL", "PROJECT_DIRECTOR", "SALES_DIRECTOR",
             "SALES_LEAD", "SALES", "SALES_ADMIN", "MARKETING", "CUSTOMER_CARE", "HANDOVER_MANAGER", "HANDOVER_STAFF", "INTERNAL_CONTROL", "SYSTEM_ADMIN"],
            ["Đền bù, giải phóng mặt bằng: ngoài phạm vi theo quyết định của chủ doanh nghiệp.",
             "Tiến độ thi công chi tiết (WBS, khối lượng, nghiệm thu từng hạng mục): hiện chỉ có mốc tiến độ."]),
        new("PROJECT_DEVELOPMENT", "Doanh nghiệp phát triển dự án",
            "Tìm quỹ đất, lập và xin chủ trương / phê duyệt dự án, quản lý thiết kế – thi công, có thể chuyển nhượng dự án hoặc hợp tác với chủ đầu tư.",
            ["land", "investment", "legal", "project", "budget", "procurement", "construction", "accounting", "finance"],
            ["property", "asset", "gis", .. Common],
            ["CEO", "CFO", "CHIEF_ACCOUNTANT", "ACCOUNTANT", "INVESTMENT_DIRECTOR", "INVESTMENT_ANALYST", "LEGAL", "PROJECT_DIRECTOR", "SITE_ENGINEER",
             "INTERNAL_CONTROL", "SYSTEM_ADMIN"],
            ["Chuyển nhượng toàn bộ / một phần dự án và hồ sơ hợp tác đầu tư (BCC, góp vốn): chưa có phân hệ riêng.",
             "Hợp đồng tư vấn / tổng thầu và thanh toán theo khối lượng: mua sắm hiện chỉ có đơn mua và hóa đơn."]),
        new("DISTRIBUTOR", "Công ty phân phối bất động sản",
            "Nhận phân phối (F1) quỹ sản phẩm từ một hoặc nhiều chủ đầu tư, tổ chức bán qua đội ngũ và đại lý cấp dưới, hưởng phí / hoa hồng.",
            ["project", "property", "pricing", "crm", "sales", "marketing"],
            ["agency", "contract", "customer-service", "accounting", "finance", "gis", .. Common],
            ["CEO", "CFO", "ACCOUNTANT", "SALES_DIRECTOR", "SALES_LEAD", "SALES", "SALES_ADMIN", "MARKETING", "CUSTOMER_CARE", "SYSTEM_ADMIN"],
            ["Hoa hồng / phí phân phối PHẢI THU từ chủ đầu tư và đối soát với chủ đầu tư: hệ thống chỉ có hoa hồng phải trả cho đại lý.",
             "Hợp đồng phân phối theo chiều nhận (doanh nghiệp là bên nhận phân phối): hợp đồng đại lý hiện ở chiều chủ đầu tư giao."]),
        new("EXCHANGE", "Sàn giao dịch bất động sản",
            "Tổ chức giới thiệu, niêm yết và thực hiện giao dịch cho nhiều dự án / chủ sở hữu; phải đáp ứng điều kiện kinh doanh dịch vụ sàn (cần đối chiếu văn bản gốc).",
            ["project", "property", "pricing", "legal", "crm", "sales", "marketing"],
            ["agency", "contract", "collection", "customer-service", "accounting", "finance", "gis", .. Common],
            ["CEO", "CFO", "ACCOUNTANT", "LEGAL", "SALES_DIRECTOR", "SALES_LEAD", "SALES", "SALES_ADMIN", "MARKETING", "CUSTOMER_CARE", "INTERNAL_CONTROL",
             "SYSTEM_ADMIN"],
            ["Niêm yết thông tin bất động sản và xác nhận giao dịch qua sàn theo quy định hiện hành: chưa có (cần đối chiếu văn bản gốc).",
             "Chứng chỉ hành nghề môi giới của nhân viên: chưa quản lý."]),
        new("BROKERAGE", "Công ty môi giới bất động sản",
            "Tìm khách, tư vấn, dẫn khách xem, đàm phán cho bên bán / mua / thuê; thu phí môi giới.",
            ["crm", "marketing"],
            ["project", "property", "sales", "customer-service", "accounting", "finance", "gis", .. Common],
            ["CEO", "ACCOUNTANT", "SALES_DIRECTOR", "SALES_LEAD", "SALES", "MARKETING", "CUSTOMER_CARE", "SYSTEM_ADMIN"],
            ["Nguồn hàng thứ cấp (chủ nhà ký gửi, tin đăng): sản phẩm hiện phải thuộc một dự án.",
             "Hợp đồng dịch vụ môi giới và phí môi giới phải thu: chưa có.",
             "Chứng chỉ hành nghề môi giới của nhân viên: chưa quản lý."]),
        new("ASSET_MANAGEMENT", "Công ty quản lý và khai thác bất động sản",
            "Vận hành tòa nhà / khu đô thị sau bàn giao: dịch vụ cư dân, bảo trì, tài sản kỹ thuật, khai thác mặt bằng.",
            ["property", "customer-service", "asset", "accounting", "finance"],
            ["project", "crm", "handover", "procurement", "budget", "portals", .. Common],
            ["CEO", "CFO", "CHIEF_ACCOUNTANT", "ACCOUNTANT", "CASHIER", "CUSTOMER_CARE", "TECHNICIAN", "SYSTEM_ADMIN"],
            ["Phí dịch vụ quản lý, điện nước, gửi xe theo kỳ: chưa có phân hệ hóa đơn định kỳ.",
             "Kinh phí bảo trì phần sở hữu chung và ban quản trị nhà chung cư: chưa có (cần đối chiếu văn bản gốc)."]),
        new("LEASING", "Công ty cho thuê bất động sản",
            "Cho thuê căn hộ, văn phòng, mặt bằng thương mại, nhà xưởng: tìm khách thuê, hợp đồng thuê, thu tiền thuê định kỳ, gia hạn.",
            ["property", "crm", "customer-service", "accounting", "finance"],
            ["project", "marketing", "pricing", "asset", "handover", "portals", .. Common],
            ["CEO", "CFO", "ACCOUNTANT", "CASHIER", "SALES_DIRECTOR", "SALES", "MARKETING", "CUSTOMER_CARE", "SYSTEM_ADMIN"],
            ["Hợp đồng thuê (kỳ hạn, tiền cọc thuê, điều chỉnh giá, gia hạn, chấm dứt) và hóa đơn tiền thuê định kỳ: chưa có – bán hàng và thu tiền hiện theo mô hình mua bán.",
             "Trạng thái sử dụng LEASED đã có ở sản phẩm nhưng chưa có giao dịch thuê sinh ra nó."]),
        new("INVESTMENT", "Công ty đầu tư và mua bán bất động sản",
            "Đánh giá cơ hội, mua tài sản / dự án, nắm giữ, khai thác và bán lại; quản lý danh mục đầu tư.",
            ["land", "investment", "legal", "accounting", "finance", "reporting"],
            ["project", "property", "crm", "sales", "contract", "collection", "budget", "asset", "gis", "hr", "ai"],
            ["CEO", "CFO", "CHIEF_ACCOUNTANT", "ACCOUNTANT", "INVESTMENT_DIRECTOR", "INVESTMENT_ANALYST", "LEGAL", "SALES", "INTERNAL_CONTROL",
             "SYSTEM_ADMIN"],
            ["Chiều MUA tài sản (hợp đồng mua, thanh toán cho bên bán) và danh mục đầu tư có định giá lại: chưa có."]),
        new("URBAN_INDUSTRIAL_PARK", "Doanh nghiệp phát triển khu đô thị / khu công nghiệp",
            "Chủ đầu tư hạ tầng quy mô lớn: đất, pháp lý nhiều giai đoạn, hạ tầng kỹ thuật, bán nền / cho thuê lại đất, dịch vụ hạ tầng.",
            ["land", "investment", "legal", "project", "property", "pricing", "crm", "sales", "contract", "collection", "construction", "procurement",
             "budget", "accounting", "finance"],
            ["marketing", "agency", "handover", "customer-service", "asset", "gis", "portals", .. Common],
            ["CEO", "CFO", "CHIEF_ACCOUNTANT", "ACCOUNTANT", "CASHIER", "INVESTMENT_DIRECTOR", "LEGAL", "PROJECT_DIRECTOR", "SITE_ENGINEER",
             "SALES_DIRECTOR", "SALES", "SALES_ADMIN", "CUSTOMER_CARE", "HANDOVER_MANAGER", "INTERNAL_CONTROL", "SYSTEM_ADMIN"],
            ["Cho thuê lại đất khu công nghiệp (trả tiền một lần / hằng năm) và phí sử dụng hạ tầng: chưa có.",
             "Quản lý nhà đầu tư thứ cấp trong khu công nghiệp: chưa có."]),
        new("CONGLOMERATE", "Tập đoàn bất động sản đa công ty, đa dự án",
            "Công ty mẹ và nhiều pháp nhân (công ty dự án, phân phối, vận hành, thi công); điều hành tập trung, báo cáo hợp nhất. Chọn thêm loại hình của từng pháp nhân.",
            ["project", "legal", "accounting", "finance", "budget", "reporting", "hr"],
            ["land", "investment", "property", "pricing", "crm", "sales", "contract", "collection", "asset", "gis", "ai"],
            ["CEO", "CFO", "CHIEF_ACCOUNTANT", "ACCOUNTANT", "INVESTMENT_DIRECTOR", "LEGAL", "PROJECT_DIRECTOR", "SALES_DIRECTOR", "INTERNAL_CONTROL",
             "SYSTEM_ADMIN"],
            ["Hợp nhất báo cáo tài chính và loại trừ giao dịch nội bộ: chưa có (GAP_AUDIT P3 #25, chờ kế toán trưởng tập đoàn chốt phương pháp).",
             "Ngân sách cấp tập đoàn / công ty / phòng ban: hiện chỉ có ngân sách dự án."]),
    ];

    public static BusinessModuleDef? Module(string key) => Modules.FirstOrDefault(m => m.Key == key);
    public static EnterpriseTypeDef? EnterpriseType(string code) => EnterpriseTypes.FirstOrDefault(t => t.Code == code);

    /// <summary>The set plus every module it depends on (transitively). Keeps a recommendation consistent with the dependency check.</summary>
    public static IReadOnlySet<string> WithDependencies(IEnumerable<string> keys)
    {
        var result = new HashSet<string>(StringComparer.Ordinal);
        var stack = new Stack<string>(keys);
        while (stack.Count > 0)
        {
            var k = stack.Pop();
            if (!result.Add(k)) continue;
            foreach (var d in Module(k)?.DependsOn ?? []) stack.Push(d);
        }
        return result;
    }
}
