using System.Text.Json;
using System.Text.Json.Nodes;
using LandBase.Modules.Contract.Contracts;
using LandBase.Platform.AI.Abstractions;
using LandBase.SharedKernel;

namespace LandBase.Modules.Contract;

// ADR-099 read tools of M11. They call the contract screens' own query service (permission ctr.contract.view, project scope, row-level security by
// legal entity). The assistant never approves, signs, confirms or cancels a contract and never concludes that a contract is legally valid.

/// <summary>ctr.contract_list – contracts the requester may see, with status, version and whether the latest checks failed.</summary>
public sealed class ContractListTool(ContractService contracts) : IAiTool
{
    public ToolDescriptor Descriptor { get; } = new("ctr.contract_list",
        "Danh sách hợp đồng bán người dùng được xem: số HĐ, loại, giao dịch, dự án, căn, giá trị (gồm VAT), trạng thái, phiên bản hiện tại / đã duyệt, " +
        "có kiểm tra FAIL hay không, ngày ký. Chỉ để xem; trợ lý không duyệt, không ký, không hủy hợp đồng.",
        ContractModule.Code, "QUERY", ActionLevel.L1Read, ContractPermissions.ContractView,
        AiToolOutput.ListSchema("""
            "projectId":{"type":"integer"},"transactionId":{"type":"integer"},
            "status":{"type":"string","enum":["DRAFT","CHECKING","LEGAL_REVIEW","PENDING_APPROVAL","APPROVED","SENT_FOR_SIGNING","SIGNED","LIQUIDATED","TERMINATED","CANCELLED"]}
            """),
        ResultTrust.Trusted, DataClass.Confidential);

    public async Task<AiToolResult> ExecuteAsync(JsonElement input, AiToolContext context, CancellationToken ct)
    {
        var limit = AiToolInput.Limit(input);
        var p = await contracts.ListAsync(new ContractListQuery(AiToolInput.Long(input, "transactionId"), AiToolInput.Long(input, "projectId"),
            AiToolInput.Str(input, "status", 30), 1, limit), ct);
        return new AiToolResult(AiToolOutput.Page(p.Total, p.Items.Select(c => (JsonNode)new JsonObject
        {
            ["contractId"] = c.Id, ["contractNo"] = c.ContractNo, ["kind"] = c.ContractKind, ["transactionNo"] = c.TransactionNo, ["projectId"] = c.ProjectId,
            ["propertyId"] = c.PropertyId, ["valueIncVat"] = c.ContractValueIncVat, ["status"] = c.Status, ["currentVersionNo"] = c.CurrentVersionNo,
            ["approvedVersionNo"] = c.ApprovedVersionNo, ["latestChecksFailed"] = c.HasFail, ["expectedSignDate"] = c.ExpectedSignDate.ToString("yyyy-MM-dd"),
            ["signedDate"] = c.SignedDate?.ToString("yyyy-MM-dd"), ["paymentMethod"] = c.PaymentMethod?.PlanName,
        }), limit), DataClass.Confidential);
    }
}

/// <summary>ctr.contract_detail – one contract: versions, latest consistency checks, payment method and payment-method amendments (ADR-090).</summary>
public sealed class ContractDetailTool(ContractService contracts, PaymentMethodChangeService changes) : IAiTool
{
    public ToolDescriptor Descriptor { get; } = new("ctr.contract_detail",
        "Chi tiết một hợp đồng: trạng thái, các phiên bản (loại, ghi chú thay đổi), kết quả lần kiểm tra nhất quán gần nhất (PASS / WARN / FAIL kèm thông điệp), " +
        "phương thức thanh toán đang áp dụng và các yêu cầu đổi phương thức thanh toán (phụ lục). Không có contractId thì đọc hợp đồng đang mở trên màn hình. " +
        "Trợ lý không kết luận hợp đồng hợp lệ về pháp lý.",
        ContractModule.Code, "QUERY", ActionLevel.L1Read, ContractPermissions.ContractView,
        AiToolInput.Schema("""{"type":"object","properties":{"contractId":{"type":"integer"}},"additionalProperties":false}"""),
        ResultTrust.Trusted, DataClass.Confidential);

    public async Task<AiToolResult> ExecuteAsync(JsonElement input, AiToolContext context, CancellationToken ct)
    {
        var id = AiToolInput.Long(input, "contractId")
                 ?? (context.CurrentEntity is { Type: ContractContextResolver.Type } e ? e.Id : throw new ArgumentException("contractId is required."));
        var c = await contracts.GetAsync(id, ct);
        JsonNode amendments;
        try
        {
            amendments = new JsonArray((await changes.ListAsync(c.TransactionId, ct)).Take(AiContextSummary.MaxItems).Select(x => (JsonNode)new JsonObject
            {
                ["changeNo"] = x.ChangeNo, ["phase"] = x.Phase, ["status"] = x.Status, ["fromTotalPrice"] = x.FromTotalPrice, ["toTotalPrice"] = x.ToTotalPrice,
                ["effectiveDate"] = x.EffectiveDate?.ToString("yyyy-MM-dd"), ["contractVersionNo"] = x.ContractVersionNo, ["submittedAt"] = x.SubmittedAt,
            }).ToArray());
        }
        catch (Exception ex) when (ex is ForbiddenException or AccessDeniedException or NotFoundException)
        {
            amendments = JsonValue.Create("Người dùng không có quyền xem yêu cầu đổi phương thức thanh toán.")!;
        }
        return new AiToolResult(new JsonObject
        {
            ["contractId"] = c.Id, ["contractNo"] = c.ContractNo, ["kind"] = c.ContractKind, ["status"] = c.Status, ["transactionNo"] = c.TransactionNo,
            ["projectId"] = c.ProjectId, ["propertyId"] = c.PropertyId, ["valueExVat"] = c.ContractValueExVat, ["vatAmount"] = c.VatAmount,
            ["landValueDeductible"] = c.LandValueDeductible, ["maintenanceFee"] = c.MaintenanceFee, ["valueIncVat"] = c.ContractValueIncVat,
            ["currentVersionNo"] = c.CurrentVersionNo, ["approvedVersionNo"] = c.ApprovedVersionNo, ["signatureMethod"] = c.SignatureMethod,
            ["signedDate"] = c.SignedDate?.ToString("yyyy-MM-dd"), ["effectiveDate"] = c.EffectiveDate?.ToString("yyyy-MM-dd"),
            ["legalReviewNote"] = c.LegalReviewNote, ["cancelReason"] = c.CancelReason,
            ["versions"] = new JsonArray(c.Versions.OrderByDescending(v => v.VersionNo).Take(AiContextSummary.MaxItems).Select(v => (JsonNode)new JsonObject
            {
                ["versionNo"] = v.VersionNo, ["kind"] = v.VersionKind, ["changeNote"] = v.ChangeNote, ["createdAt"] = v.CreatedAt,
            }).ToArray()),
            ["latestChecks"] = new JsonArray(c.LatestChecks.Select(x => (JsonNode)new JsonObject
            {
                ["check"] = x.CheckCode, ["result"] = x.Result, ["message"] = x.Message, ["versionNo"] = x.VersionNo, ["asOf"] = x.AsOfDate.ToString("yyyy-MM-dd"),
            }).ToArray()),
            ["paymentMethod"] = AiToolOutput.Node(c.PaymentMethod),
            ["paymentMethodChanges"] = amendments,
        }, DataClass.Confidential);
    }
}

/// <summary>AI context protocol: the contract on screen.</summary>
public sealed class ContractContextResolver(ContractService contracts) : AiContextResolver
{
    public const string Type = "ctr.Contract";
    public override string EntityType => Type;

    protected override async Task<AiToolResult> LoadAsync(long id, CancellationToken ct)
    {
        var c = await contracts.GetAsync(id, ct);
        return new AiToolResult(AiContextSummary.Of(c, "versions", "signedDocumentId", "createdBy", "snapshot"), DataClass.Confidential);
    }
}
