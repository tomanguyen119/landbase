using System.Text.Json;
using LandBase.Modules.Collection.Contracts;
using LandBase.Modules.Contract.Contracts;
using LandBase.Modules.Handover.Contracts;
using LandBase.Modules.Property.Contracts;
using LandBase.Modules.Sales.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;

namespace LandBase.Modules.Handover;

/// <summary>One handover requirement of the system list (10 §7.2; slice 1 – a configurable list per project is a later slice, BQ-115).</summary>
public sealed record RequirementDefinition(string Code, string Group, string Mode, string Name, string Description);

public sealed record RequirementResult(string RequirementCode, string GroupCode, string EvaluationMode, string Result, string? Message,
    string? EvidenceJson, long? EvidenceDocumentId, decimal? ShortfallAmount, string? Note);

/// <summary>What the system computed for the AUTO requirements, with the rule version applied (null = rule missing → NOT_CHECKED).</summary>
internal sealed record AutoEvaluation(IReadOnlyList<RequirementResult> Results, ResolvedRule? Rule, DateOnly FinancialAsOf, decimal Shortfall);

public static class HandoverRequirements
{
    public const string ContractValid = "CTR_VALID";
    public const string DealActive = "DEAL_ACTIVE";
    public const string CustomerInfo = "CUSTOMER_INFO";
    public const string FinDuePaid = "FIN_DUE_PAID";
    public const string FinRequired = "FIN_REQUIRED_ITEMS";
    public const string TechConstruction = "TECH_CONSTRUCTION_DONE";
    public const string TechInternalQc = "TECH_INTERNAL_QC";
    public const string TechNoBlockingDefect = "TECH_NO_BLOCKING_DEFECT";
    public const string DocPackage = "DOC_HANDOVER_PACKAGE";

    public static readonly IReadOnlyList<RequirementDefinition> All =
    [
        new(ContractValid, "CONTRACT", "AUTO", "Hợp đồng mua bán đã ký, có hiệu lực", "Hợp đồng của giao dịch ở trạng thái SIGNED, ngày hiệu lực không sau ngày kiểm tra."),
        new(DealActive, "CONTRACT", "AUTO", "Giao dịch còn hiệu lực, không đang thanh lý",
            "Giao dịch ở trạng thái CONTRACT_SIGNED và đang hoạt động; căn ở trạng thái bán CONTRACT_SIGNED."),
        new(CustomerInfo, "CONTRACT", "MANUAL", "Thông tin người nhận bàn giao đã xác minh",
            "Khách hàng / người được ủy quyền nhận bàn giao đã được đối chiếu giấy tờ (người lập ghi nhận, kèm chứng từ hoặc ghi chú)."),
        new(FinDuePaid, "FINANCIAL", "AUTO", "Đã thu đủ các đợt đến hạn theo quy tắc",
            "Theo quy tắc HDO_FINANCIAL_CONDITIONS đã duyệt. Chưa có quy tắc: NOT_CHECKED – không mặc định phải thanh toán 100%."),
        new(FinRequired, "FINANCIAL", "AUTO", "Đã thu đủ các khoản bắt buộc trước bàn giao",
            "Các loại khoản / đợt theo sự kiện mà quy tắc HDO_FINANCIAL_CONDITIONS yêu cầu thu đủ (ví dụ phí bảo trì, đợt khi bàn giao)."),
        new(TechConstruction, "TECHNICAL", "AUTO", "Căn đã nghiệm thu kỹ thuật", "Trạng thái thi công của căn là TECHNICALLY_ACCEPTED hoặc HANDOVER_READY."),
        new(TechNoBlockingDefect, "TECHNICAL", "AUTO", "Không còn lỗi chặn bàn giao",
            "Không có lỗi nào của căn được đánh dấu chặn bàn giao mà chưa đóng / hủy (ADR-023)."),
        new(TechInternalQc, "TECHNICAL", "MANUAL", "Kiểm tra nội bộ trước bàn giao đạt", "Biên bản kiểm tra nội bộ (QC) của căn – người lập ghi nhận kèm chứng từ."),
        new(DocPackage, "DOCUMENT", "MANUAL", "Bộ hồ sơ bàn giao đã chuẩn bị", "Hướng dẫn sử dụng, bản vẽ, danh mục trang thiết bị, chìa khóa / thẻ…"),
    ];

    public static RequirementDefinition Get(string code) => All.First(r => r.Code == code);

    /// <summary>PASS only when nothing FAILs and nothing is left NOT_CHECKED (a missing rule is INCOMPLETE, never PASS).</summary>
    public static string Outcome(IEnumerable<RequirementResult> results)
    {
        var list = results.ToList();
        if (list.Any(r => r.Result == "FAIL")) return "FAIL";
        if (list.Any(r => r.Result == "NOT_CHECKED")) return "INCOMPLETE";
        return "PASS";
    }

    /// <summary>Signature of the AUTO results used to detect that the facts changed between preparation and confirmation.</summary>
    public static string Signature(IEnumerable<RequirementResult> results) =>
        string.Join("|", results.Where(r => r.EvaluationMode == "AUTO").OrderBy(r => r.RequirementCode)
            .Select(r => $"{r.RequirementCode}:{r.Result}:{r.ShortfallAmount ?? 0:0.####}"));
}

/// <summary>Computes the AUTO requirements of a handover item from the owning modules' read contracts (no AI, no direct writes).</summary>
public sealed class RequirementEvaluator(IDbSession db, IContractDirectory contracts, ISalesContracting sales, IPropertySalesDirectory properties,
    ICollectionQuery collection, IBusinessRules rules) : RepositoryBase(db)
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <param name="checkDate">Business date of the check.</param>
    /// <param name="plannedDate">Planned handover date (appointment, else plan date) – the reference date when the rule says PLANNED_HANDOVER_DATE.</param>
    /// <param name="forcedAsOf">Completion: the handover date of the signed minutes, whatever the rule says.</param>
    internal async Task<AutoEvaluation> EvaluateAsync(long legalEntityId, long projectId, long propertyId, long transactionId, long contractId,
        DateOnly checkDate, DateOnly? plannedDate, DateOnly? forcedAsOf, CancellationToken ct)
    {
        var results = new List<RequirementResult>();
        var contract = await contracts.GetAsync(contractId, ct);
        var contractOk = contract is { Status: "SIGNED" } && contract.TransactionId == transactionId && contract.EffectiveDate is { } eff && eff <= checkDate;
        results.Add(Auto(HandoverRequirements.ContractValid, contractOk ? "PASS" : "FAIL",
            contractOk ? $"Hợp đồng {contract!.ContractNo} có hiệu lực từ {contract.EffectiveDate:dd/MM/yyyy}."
                : contract is null ? "Không tìm thấy hợp đồng." : $"Hợp đồng {contract.ContractNo} ở trạng thái {contract.Status}.",
            new { contractId, contract?.ContractNo, contract?.Status, contract?.EffectiveDate }));

        var deal = await sales.GetDealAsync(transactionId, ct);
        var unit = await properties.StatusesAsync(propertyId, ct);
        var dealOk = deal is { Status: "CONTRACT_SIGNED", IsActive: true } && unit?.SalesStatus == "CONTRACT_SIGNED";
        results.Add(Auto(HandoverRequirements.DealActive, dealOk ? "PASS" : "FAIL",
            dealOk ? "Giao dịch đã ký hợp đồng và đang hiệu lực." : $"Giao dịch {deal?.Status ?? "?"}, căn {unit?.SalesStatus ?? "?"}.",
            new { transactionId, DealStatus = deal?.Status, deal?.IsActive, PropertySalesStatus = unit?.SalesStatus }));

        var techOk = unit?.ConstructionStatus is "TECHNICALLY_ACCEPTED" or "HANDOVER_READY";
        results.Add(Auto(HandoverRequirements.TechConstruction, techOk ? "PASS" : "FAIL",
            techOk ? "Căn đã nghiệm thu kỹ thuật." : $"Trạng thái thi công: {unit?.ConstructionStatus ?? "?"}.", new { unit?.ConstructionStatus }));

        var blocking = (await QueryAsync<string>("""
            SELECT DefectNo FROM hdo.Defect
            WHERE PropertyId = @propertyId AND BlocksHandover = 1 AND Status NOT IN ('CLOSED', 'CANCELLED') AND IsDeleted = 0 ORDER BY Id;
            """, new { propertyId })).ToList();
        results.Add(Auto(HandoverRequirements.TechNoBlockingDefect, blocking.Count == 0 ? "PASS" : "FAIL",
            blocking.Count == 0 ? "Không có lỗi chặn bàn giao đang mở." : $"Còn {blocking.Count} lỗi chặn bàn giao: {string.Join(", ", blocking)}.",
            new { openBlockingDefects = blocking }));

        var rule = await rules.ResolveAsync(HandoverRules.FinancialConditions, new RuleScope(legalEntityId, projectId), checkDate, ct);
        var asOf = forcedAsOf ?? checkDate;
        decimal shortfall = 0;
        if (rule is null)
        {
            const string missing = "Chưa có quy tắc HDO_FINANCIAL_CONDITIONS được duyệt cho dự án – chưa kiểm tra (không mặc định 100%).";
            results.Add(Auto(HandoverRequirements.FinDuePaid, "NOT_CHECKED", missing, null));
            results.Add(Auto(HandoverRequirements.FinRequired, "NOT_CHECKED", missing, null));
        }
        else
        {
            var conditions = FinancialConditions.Parse(rule.ValueJson);
            if (forcedAsOf is null && conditions.AsOf == FinancialConditions.PlannedHandoverDate) asOf = plannedDate ?? checkDate;
            var schedule = await collection.CurrentScheduleAsync(transactionId, ct);
            if (schedule is not { ScheduleKind: "CONTRACT", Status: "ACTIVE" })
            {
                var msg = "Giao dịch chưa có lịch thanh toán theo hợp đồng đang hiệu lực.";
                results.Add(Auto(HandoverRequirements.FinDuePaid, "FAIL", msg, new { ScheduleStatus = schedule?.Status }));
                results.Add(Auto(HandoverRequirements.FinRequired, "FAIL", msg, new { ScheduleStatus = schedule?.Status }));
            }
            else
            {
                var e = FinancialEvaluator.Evaluate(conditions, schedule.Installments, asOf);
                shortfall = e.TotalShortfall;
                results.Add(Financial(HandoverRequirements.FinDuePaid, e.DuePaid, rule, asOf, schedule));
                results.Add(Financial(HandoverRequirements.FinRequired, e.RequiredComponents, rule, asOf, schedule));
            }
        }
        return new AutoEvaluation(results, rule, asOf, shortfall);
    }

    private static RequirementResult Financial(string code, FinancialRequirementResult r, ResolvedRule rule, DateOnly asOf, CollectionScheduleInfo s) =>
        new(code, HandoverRequirements.Get(code).Group, "AUTO", r.Applicable ? (r.Pass ? "PASS" : "FAIL") : "NOT_APPLICABLE", r.Message,
            JsonSerializer.Serialize(new { rule.RuleCode, RuleVersionId = rule.VersionId, rule.VersionNo, asOf, ScheduleId = s.Id, s.ScheduleNo, r.Shortfall,
                r.Lines }, Json), null, r.Applicable ? r.Shortfall : null, null);

    private static RequirementResult Auto(string code, string result, string message, object? evidence) =>
        new(code, HandoverRequirements.Get(code).Group, "AUTO", result, message, evidence is null ? null : JsonSerializer.Serialize(evidence, Json), null, null,
            null);
}
