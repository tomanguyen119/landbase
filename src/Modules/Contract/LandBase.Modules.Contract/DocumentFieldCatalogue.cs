using LandBase.Platform.Abstractions;

namespace LandBase.Modules.Contract;

[System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter<MergeFieldKind>))]
public enum MergeFieldKind { Text, Date, Money, Number, Percent }

/// <param name="Pii">Personal data from CRM (identity, date of birth, address, phone, e-mail): needs crm.customer.pii.view when generating.</param>
public sealed record MergeFieldDto(string Code, string Label, MergeFieldKind Kind, bool Pii = false);
public sealed record MergeGroupDto(string Code, string Label, IReadOnlyList<MergeFieldDto> Fields);
public sealed record MergeBlockDto(string Code, string Label, IReadOnlyList<MergeFieldDto> Fields);
public sealed record MergeCustomFieldDto(string Code, string Label, string EntityType, string DataType);
public sealed record DocumentFieldReferenceDto(string DocumentType, string Label, string SourceLabel, IReadOnlyList<MergeGroupDto> Groups,
    IReadOnlyList<MergeBlockDto> Blocks, IReadOnlyList<MergeCustomFieldDto> CustomFields, string WordsSuffix);

/// <summary>
/// The merge fields a template may use, per document type (ADR-085) – defined in code, shown on the template screen. A money field
/// <c>{{x}}</c> also has <c>{{x.words}}</c> (amount in Vietnamese words). Custom fields: <c>{{cf.CODE}}</c> (contract),
/// <c>{{cf.property.CODE}}</c>, <c>{{cf.customer.CODE}}</c>, <c>{{cf.project.CODE}}</c> – only active, non-sensitive definitions (ADR-079).
/// </summary>
public static class DocumentFieldCatalogue
{
    public const string WordsSuffix = ".words";

    public static readonly IReadOnlyDictionary<string, (string Label, string Source)> Types = new Dictionary<string, (string, string)>
    {
        [GeneratedDocumentTypes.SaleContract] = ("Hợp đồng mua bán", "Hợp đồng"),
        [GeneratedDocumentTypes.DepositAgreement] = ("Thỏa thuận đặt cọc", "Giao dịch"),
        [GeneratedDocumentTypes.PaymentNotice] = ("Phiếu báo thanh toán", "Đợt thanh toán"),
        [GeneratedDocumentTypes.HandoverNotice] = ("Thông báo bàn giao", "Căn bàn giao"),
        [GeneratedDocumentTypes.HandoverMinutes] = ("Biên bản bàn giao", "Căn bàn giao"),
        [GeneratedDocumentTypes.LatePenaltyNotice] = ("Thông báo phạt chậm thanh toán", "Thông báo phạt"),
        [GeneratedDocumentTypes.PaymentMethodAmendment] = ("Phụ lục đổi phương thức thanh toán", "Đề nghị đổi phương thức thanh toán"),
    };

    /// <summary>Custom-field prefixes → entity type.</summary>
    public static readonly IReadOnlyList<(string Prefix, string EntityType)> CustomFieldPrefixes =
    [
        ("cf.property.", CustomFieldEntityTypes.Property), ("cf.customer.", CustomFieldEntityTypes.Customer), ("cf.project.", CustomFieldEntityTypes.Project),
        ("cf.", CustomFieldEntityTypes.Contract),
    ];

    private static MergeFieldDto T(string code, string label, bool pii = false) => new(code, label, MergeFieldKind.Text, pii);
    private static MergeFieldDto D(string code, string label, bool pii = false) => new(code, label, MergeFieldKind.Date, pii);
    private static MergeFieldDto M(string code, string label) => new(code, label, MergeFieldKind.Money);
    private static MergeFieldDto N(string code, string label) => new(code, label, MergeFieldKind.Number);
    private static MergeFieldDto P(string code, string label) => new(code, label, MergeFieldKind.Percent);

    private static readonly MergeFieldDto[] PartyPii =
    [
        T("idType", "Loại giấy tờ", true), T("idNumber", "Số giấy tờ", true), D("idIssuedDate", "Ngày cấp", true), T("idIssuedPlace", "Nơi cấp", true),
        D("dateOfBirth", "Ngày sinh", true), T("address", "Địa chỉ thường trú", true), T("phone", "Điện thoại", true), T("email", "E-mail", true),
    ];

    private static readonly MergeGroupDto[] Common =
    [
        new("doc", "Tài liệu", [D("doc.today", "Ngày lập tài liệu"), T("doc.generatedBy", "Người lập")]),
        new("legalEntity", "Chủ đầu tư (pháp nhân)", [T("legalEntity.name", "Tên pháp nhân"), T("legalEntity.shortName", "Tên viết tắt"),
            T("legalEntity.taxCode", "Mã số thuế"), T("legalEntity.enterpriseRegNo", "Số ĐKKD"), T("legalEntity.address", "Địa chỉ trụ sở"),
            T("legalEntity.representative", "Người đại diện theo pháp luật"), T("legalEntity.representativeTitle", "Chức vụ người đại diện")]),
        new("project", "Dự án", [T("project.code", "Mã dự án"), T("project.name", "Tên dự án")]),
        new("property", "Sản phẩm", [T("property.code", "Mã căn / sản phẩm"), T("property.typeName", "Loại sản phẩm"),
            T("property.subdivisionCode", "Mã phân khu / tòa (block)"), T("property.subdivisionName", "Tên phân khu / tòa (block)"),
            T("property.floorNo", "Tầng"), T("property.unitNo", "Số căn"), T("property.direction", "Hướng"), T("property.view", "View"),
            N("property.bedrooms", "Số phòng ngủ"), N("property.bathrooms", "Số phòng vệ sinh"), N("property.netAreaM2", "Diện tích thông thủy (m²)"),
            N("property.grossAreaM2", "Diện tích tim tường (m²)"), N("property.landAreaM2", "Diện tích đất (m²)"), N("property.floorAreaM2", "Diện tích sàn (m²)"),
            T("property.landUseTerm", "Thời hạn sử dụng đất")]),
        new("buyer", "Bên mua (khách đứng tên chính)", [T("buyer.code", "Mã khách hàng"), T("buyer.fullName", "Họ tên / tên tổ chức"),
            T("buyer.type", "Loại khách (cá nhân / tổ chức)"), T("buyer.nationality", "Quốc tịch (mã)"),
            ..PartyPii.Select(f => f with { Code = "buyer." + f.Code })]),
        new("transaction", "Giao dịch", [T("transaction.number", "Số giao dịch"), T("quotation.number", "Số báo giá")]),
        new("price", "Giá bán (theo báo giá đã chấp nhận)", [M("price.listPriceExVat", "Giá niêm yết chưa VAT"), M("price.discountTotal", "Tổng chiết khấu"),
            M("price.netPriceExVat", "Giá bán chưa VAT"), M("price.landValueDeductible", "Giá trị quyền sử dụng đất (không chịu VAT)"),
            M("price.vatAmount", "Thuế GTGT"), M("price.maintenanceFee", "Kinh phí bảo trì"), M("price.totalPrice", "Tổng giá trị")]),
        new("deposit", "Đặt cọc", [T("deposit.number", "Số phiếu cọc"), M("deposit.amount", "Số tiền cọc"), M("deposit.paidAmount", "Số tiền cọc đã nộp"),
            M("deposit.totalPaid", "Tổng tiền cọc đã nộp của giao dịch")]),
        new("contract", "Hợp đồng", [T("contract.number", "Số hợp đồng"), M("contract.valueExVat", "Giá trị HĐ chưa VAT"), M("contract.vatAmount", "Thuế GTGT trong HĐ"),
            M("contract.valueIncVat", "Giá trị HĐ gồm VAT"), M("contract.maintenanceFee", "Kinh phí bảo trì trong HĐ"),
            D("contract.expectedSignDate", "Ngày dự kiến ký"), D("contract.signedDate", "Ngày ký"), D("contract.effectiveDate", "Ngày hiệu lực")]),
        new("paymentMethod", "Phương thức thanh toán (ADR-089)", [T("paymentMethod.code", "Mã phương thức thanh toán"),
            T("paymentMethod.name", "Tên phương thức thanh toán"), T("paymentMethod.penaltyRate", "Mức phạt chậm thanh toán"),
            N("paymentMethod.penaltyGraceDays", "Số ngày ân hạn phạt"), T("paymentMethod.penaltyCap", "Mức trần tiền phạt")]),
    ];

    private static readonly MergeBlockDto[] CommonBlocks =
    [
        new("parties", "Các bên mua (đồng sở hữu)", [T("role", "Vai trò"), T("code", "Mã khách hàng"), T("fullName", "Họ tên"), P("ownershipPct", "Tỷ lệ sở hữu"),
            ..PartyPii]),
        new("promotions", "Chính sách / khuyến mãi đã áp dụng", [T("code", "Mã chính sách"), T("name", "Nội dung"), M("amount", "Số tiền giảm")]),
        new("installments", "Lịch thanh toán", [N("seqNo", "Đợt"), T("name", "Tên đợt"), D("dueDate", "Hạn thanh toán"),
            T("dueTerm", "Thời hạn thanh toán (ngày nếu đã biết, nếu chưa: điều kiện bằng chữ)"), T("dueTermText", "Điều kiện đến hạn (bằng chữ)"),
            M("amountDue", "Số tiền phải trả"),
            M("principalExVat", "Tiền gốc chưa VAT"), M("vatAmount", "Thuế GTGT"), M("amountPaid", "Đã thanh toán"), M("outstanding", "Còn phải trả")]),
    ];

    private static readonly Dictionary<string, (MergeGroupDto[] Groups, MergeBlockDto[] Blocks)> Specific = new()
    {
        [GeneratedDocumentTypes.SaleContract] = ([], []),
        [GeneratedDocumentTypes.DepositAgreement] = ([], []),
        [GeneratedDocumentTypes.PaymentNotice] = ([new("notice", "Đợt được báo thanh toán", [T("notice.scheduleNo", "Số lịch thanh toán"),
            N("notice.seqNo", "Đợt số"), T("notice.installmentName", "Tên đợt"), D("notice.dueDate", "Hạn thanh toán"),
            T("notice.dueTerm", "Thời hạn thanh toán (ngày nếu đã biết, nếu chưa: điều kiện bằng chữ)"), M("notice.amountDue", "Số tiền của đợt"),
            M("notice.amountPaid", "Đã thanh toán"), M("notice.outstanding", "Số tiền cần thanh toán")])], []),
        [GeneratedDocumentTypes.HandoverNotice] = ([Handover()], []),
        [GeneratedDocumentTypes.HandoverMinutes] = ([Handover()], []),
        [GeneratedDocumentTypes.LatePenaltyNotice] = ([new("penalty", "Thông báo phạt", [T("penalty.noticeNo", "Số thông báo"),
            D("penalty.periodTo", "Tính đến ngày"), M("penalty.totalAmount", "Tổng tiền phạt")])],
            [new("penaltyLines", "Chi tiết tiền phạt theo đợt", [N("seqNo", "Đợt"), T("installmentName", "Tên đợt"), D("periodFrom", "Từ ngày"),
                D("periodTo", "Đến ngày"), N("days", "Số ngày chậm"), M("overdueAmount", "Số tiền chậm trả"), M("amount", "Tiền phạt")])]),
        // ADR-090: the installments block is the amended (current) schedule – money already collected stays on its installments.
        [GeneratedDocumentTypes.PaymentMethodAmendment] = ([new("change", "Đổi phương thức thanh toán", [T("change.number", "Số đề nghị"),
            T("change.reason", "Lý do"), D("change.effectiveDate", "Ngày hiệu lực của phụ lục"), T("change.fromMethod", "Phương thức cũ"),
            T("change.toMethod", "Phương thức mới"), M("change.paidAmount", "Số tiền đã thanh toán (giữ nguyên)"),
            N("change.contractVersionNo", "Phiên bản hợp đồng của phụ lục"),
            // ADR-092: the price before / after (a method may change the price after signing) and the formula used
            M("change.oldTotalPrice", "Tổng giá trị trước phụ lục (gồm VAT, phí bảo trì)"), M("change.newTotalPrice", "Tổng giá trị theo phụ lục (gồm VAT, phí bảo trì)"),
            M("change.priceDifference", "Chênh lệch giá trị (mới − cũ)"), T("change.priceFormula", "Công thức giá đã dùng (mã và phiên bản)")])], []),
    };

    private static MergeGroupDto Handover() => new("handover", "Bàn giao", [T("handover.planNo", "Số kế hoạch bàn giao"), T("handover.planName", "Tên đợt bàn giao"),
        N("handover.attemptNo", "Lần bàn giao"), D("handover.plannedDate", "Ngày dự kiến"), D("handover.appointmentDate", "Ngày hẹn"),
        T("handover.appointmentTime", "Giờ hẹn"), T("handover.location", "Địa điểm"), T("handover.minutesNo", "Số biên bản (đã ký)"),
        D("handover.handoverDate", "Ngày bàn giao"), N("handover.areaM2", "Diện tích bàn giao (m²)"), N("handover.electricMeter", "Chỉ số điện"),
        N("handover.waterMeter", "Chỉ số nước"), N("handover.keysCount", "Số chìa khóa"), N("handover.accessCardsCount", "Số thẻ ra vào")]);

    public static bool IsKnownType(string? type) => type is not null && Types.ContainsKey(type);

    public static IReadOnlyList<MergeGroupDto> Groups(string type) => [.. Common, .. Specific[type].Groups];
    public static IReadOnlyList<MergeBlockDto> Blocks(string type) => [.. CommonBlocks, .. Specific[type].Blocks];

    /// <summary>Document-level fields of the type by code (money fields also under their ".words" code, as Text).</summary>
    public static IReadOnlyDictionary<string, MergeFieldDto> Fields(string type) => Expand(Groups(type).SelectMany(g => g.Fields));

    public static IReadOnlyDictionary<string, MergeFieldDto> BlockFields(string type, string block) =>
        Blocks(type).FirstOrDefault(b => b.Code == block) is { } b ? Expand(b.Fields) : new Dictionary<string, MergeFieldDto>();

    private static Dictionary<string, MergeFieldDto> Expand(IEnumerable<MergeFieldDto> fields)
    {
        var map = new Dictionary<string, MergeFieldDto>(StringComparer.Ordinal);
        foreach (var f in fields)
        {
            map[f.Code] = f;
            if (f.Kind == MergeFieldKind.Money) map[f.Code + WordsSuffix] = new MergeFieldDto(f.Code + WordsSuffix, f.Label + " (bằng chữ)", MergeFieldKind.Text);
        }
        return map;
    }

    /// <summary>(entity type, field code) of a custom-field merge code, or null when the code is not a custom field.</summary>
    public static (string EntityType, string FieldCode)? CustomField(string code)
    {
        foreach (var (prefix, entityType) in CustomFieldPrefixes)
            if (code.StartsWith(prefix, StringComparison.Ordinal) && code.Length > prefix.Length && !code[prefix.Length..].Contains('.'))
                return (entityType, code[prefix.Length..]);
        return null;
    }
}
