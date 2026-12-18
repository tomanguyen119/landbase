using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LandBase.Modules.Contract.Contracts;
using LandBase.Modules.Crm.Contracts;
using LandBase.Modules.Project.Contracts;
using LandBase.Modules.Property.Contracts;
using LandBase.Modules.Sales.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Modules.Contract;

public sealed record SnapshotParty(long CustomerId, string PartyRole, decimal? OwnershipPct);

/// <summary>
/// The data of a contract version (03 §2.5 #2): what the uploaded file must say. Serialized once with fixed options and hashed (SHA-256) together
/// with the file reference; a later check compares the live data with it. Holds ids and amounts only – no personal data. Since ADR-089 it also
/// holds the payment method's name, the due term in words of each installment and the late-penalty policy the method references.
/// </summary>
public sealed record ContractSnapshot(int SchemaVersion, long TransactionId, string TransactionNo, long ProjectId, long SubdivisionId, long PropertyId,
    long QuotationId, string QuotationNo, long TemplateId, string TemplateCode, int TemplateVersionNo, long DocumentId, int DocumentVersionNo,
    long SignerUserId, DateOnly ExpectedSignDate, decimal PriceExVat, decimal DiscountTotal, decimal NetPriceExVat, decimal LandValueDeductible,
    decimal VatAmount, decimal MaintenanceFee, decimal TotalPrice, decimal DepositsPaid, string DepositOffset, long PaymentPlanTemplateId,
    IReadOnlyList<SnapshotParty> Parties, IReadOnlyList<ContractInstallment> Schedule, IReadOnlyList<QuoteRuleVersion> Rules,
    string? PaymentMethodName = null, long? PenaltyPolicyId = null)
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = false };

    public string ToJson() => JsonSerializer.Serialize(this, Json);
    public static ContractSnapshot FromJson(string json) =>
        JsonSerializer.Deserialize<ContractSnapshot>(json, Json) ?? throw new InvalidOperationException("Empty contract snapshot.");

    /// <summary>SHA-256 over the canonical snapshot JSON (the file reference is part of it).</summary>
    public static byte[] Hash(string json) => SHA256.HashData(Encoding.UTF8.GetBytes(json));
}

public sealed record CheckResult(string CheckCode, string Result, string Message, string? DetailJson = null);

/// <summary>Contract facts the checks need (from ctr.Contract).</summary>
internal sealed record CheckSubject(long ContractId, long LegalEntityId, long TransactionId, long ProjectId, long PropertyId, long TemplateId,
    long SignerUserId, decimal ContractValueExVat, decimal LandValueDeductible, decimal VatAmount, decimal MaintenanceFee, decimal ContractValueIncVat,
    ContractSnapshot Snapshot);

/// <summary>
/// The ten checks of a sale contract (03 §2.5 #3, ADR-020), deterministic and read-only. A FAIL blocks legal review, approval and signing;
/// a WARN must be acknowledged with a note by legal. Everything is recomputed from the owning modules on <c>asOf</c> (the expected signing
/// date before signing, the signed date when the signed copy is verified).
/// </summary>
public sealed class ContractChecker(IDbSession db, ISalesContracting sales, ICustomerDirectory customers, IContractScheduling scheduling,
    IProjectDirectory projects, ISigningAuthorities authorities, IBusinessRules rules) : RepositoryBase(db)
{
    public const string PartyMatch = "PARTY_MATCH";
    public const string PropertyAvailable = "PROPERTY_AVAILABLE";
    public const string PriceMatchQuotation = "PRICE_MATCH_QUOTATION";
    public const string PolicyValid = "POLICY_VALID";
    public const string ScheduleMatch = "SCHEDULE_MATCH";
    public const string PaymentCaps = "PAYMENT_CAPS";
    public const string SalesGateContract = "SALES_GATE_CONTRACT";
    public const string SigningAuthority = "SIGNING_AUTHORITY";
    public const string ForeignEligibility = "FOREIGN_ELIGIBILITY";
    public const string TemplateCurrent = "TEMPLATE_CURRENT";

    public static readonly string[] All = [PartyMatch, PropertyAvailable, PriceMatchQuotation, PolicyValid, ScheduleMatch, PaymentCaps, SalesGateContract,
        SigningAuthority, ForeignEligibility, TemplateCurrent];

    /// <summary>Deposit offset implemented by the schedule calculator (BQ-65): deposits paid are deducted from principal installments in order.</summary>
    public const string PrincipalInSequence = "PRINCIPAL_IN_SEQUENCE";

    /// <summary>SAL_DEPOSIT_OFFSET effective on the date; throws RULE_NOT_CONFIGURED / CTR_DEPOSIT_OFFSET_UNSUPPORTED.</summary>
    public async Task<string> RequireDepositOffsetAsync(long legalEntityId, long projectId, DateOnly date, CancellationToken ct)
    {
        var rule = await rules.RequireAsync(ContractRules.DepositOffset, new RuleScope(legalEntityId, projectId), date, ct);
        using var doc = JsonDocument.Parse(rule.ValueJson);
        var mode = doc.RootElement.TryGetProperty("offsetInto", out var v) ? v.GetString() : null;
        if (mode != PrincipalInSequence)
            throw new BusinessRuleException("CTR_DEPOSIT_OFFSET_UNSUPPORTED", $"Cách trừ tiền cọc '{mode}' chưa được hỗ trợ (chỉ {PrincipalInSequence}).");
        return mode;
    }

    /// <summary>The schedule of a deal on a date (M06's calculator, deposits paid deducted).</summary>
    public Task<ContractSchedule> ScheduleAsync(SalesDealInfo deal, SalesQuotationInfo q, DateOnly date, CancellationToken ct) =>
        scheduling.ScheduleAsync(new ContractScheduleRequest(deal.ProjectId, deal.LegalEntityId, q.PaymentPlanTemplateId, q.NetPriceExVat, q.VatAmount,
            q.MaintenanceFee, deal.DepositsPaid, date), ct);

    internal async Task<IReadOnlyList<CheckResult>> RunAsync(CheckSubject c, DateOnly asOf, CancellationToken ct)
    {
        var s = c.Snapshot;
        var results = new List<CheckResult>();
        var deal = await sales.GetDealAsync(c.TransactionId, ct);
        if (deal is null)
            return All.Select(code => new CheckResult(code, "FAIL", "Không tìm thấy giao dịch của hợp đồng.")).ToList();

        // 1. Parties: unchanged since the version, identified, ownership 100 %.
        var live = deal.Parties.Select(p => new SnapshotParty(p.CustomerId, p.PartyRole, p.OwnershipPct)).OrderBy(p => p.CustomerId).ThenBy(p => p.PartyRole).ToList();
        var snap = s.Parties.OrderBy(p => p.CustomerId).ThenBy(p => p.PartyRole).ToList();
        var infos = new List<CustomerSaleInfo>();
        foreach (var p in live)
            if (await customers.GetAsync(p.CustomerId, deal.LegalEntityId, ct) is { } info) infos.Add(info);
        var owners = live.Where(p => p.PartyRole is "BUYER" or "CO_BUYER").ToList();
        if (!live.SequenceEqual(snap))
            results.Add(new(PartyMatch, "FAIL", "Bên mua của giao dịch đã thay đổi so với phiên bản hợp đồng – lập phiên bản mới."));
        else if (infos.Count != live.Count || !owners.Any(p => p.PartyRole == "BUYER"))
            results.Add(new(PartyMatch, "FAIL", "Thiếu bên mua hoặc khách hàng không còn liên kết với pháp nhân."));
        else if (owners.Sum(p => p.OwnershipPct ?? 0) != 100)
            results.Add(new(PartyMatch, "FAIL", $"Tổng tỷ lệ sở hữu của bên mua là {owners.Sum(p => p.OwnershipPct ?? 0):0.##}% (phải 100%)."));
        else if (infos.Any(i => !i.HasIdentity))
            results.Add(new(PartyMatch, "FAIL", "Có bên tham gia chưa có giấy tờ định danh.",
                Detail(infos.Where(i => !i.HasIdentity).Select(i => i.CustomerCode))));
        else if (infos.Any(i => !i.HasVerifiedIdentity))
            results.Add(new(PartyMatch, "WARN", "Có bên tham gia có giấy tờ chưa được xác minh – pháp chế đối chiếu bản gốc.",
                Detail(infos.Where(i => !i.HasVerifiedIdentity).Select(i => i.CustomerCode))));
        else results.Add(new(PartyMatch, "PASS", $"{live.Count} bên tham gia khớp phiên bản, đã xác minh giấy tờ, sở hữu 100%."));

        // 2. Property: the deal is still the active one of the property and is being contracted.
        results.Add(deal.IsActive && deal.Status == "CONTRACT_DRAFTING" && deal.PropertyId == c.PropertyId && deal.PropertyId == s.PropertyId
            ? new(PropertyAvailable, "PASS", $"Giao dịch {deal.TransactionNo} đang hiệu lực trên căn, trạng thái soạn hợp đồng.")
            : new(PropertyAvailable, "FAIL", $"Giao dịch không còn ở trạng thái soạn hợp đồng trên căn này (hiện: {deal.Status})."));

        // 3. Price = accepted quotation (the contract never re-prices).
        var q = deal.AcceptedQuotation;
        var priceOk = q is not null && q.Id == s.QuotationId && q.NetPriceExVat == c.ContractValueExVat && q.VatAmount == c.VatAmount
                      && q.MaintenanceFee == c.MaintenanceFee && q.LandValueDeductible == c.LandValueDeductible
                      && s.NetPriceExVat == c.ContractValueExVat && s.VatAmount == c.VatAmount;
        results.Add(priceOk
            ? new(PriceMatchQuotation, "PASS", $"Giá trị hợp đồng khớp báo giá đã chấp nhận {q!.QuotationNo}.")
            : new(PriceMatchQuotation, "FAIL", "Giá trị hợp đồng không khớp báo giá đang được chấp nhận của giao dịch."));

        // 4. Policies: frozen into the quotation when the customer accepted it (03 §2.4) – nothing to re-evaluate here.
        results.Add(q is not null
            ? new(PolicyValid, "PASS", $"Chính sách bán hàng đã chốt trong báo giá {q.QuotationNo} khi khách chấp nhận.")
            : new(PolicyValid, "FAIL", "Giao dịch không có báo giá đã chấp nhận."));

        // 5–6. Schedule (recomputed on asOf with the deposits paid now) and payment caps.
        if (q is null)
        {
            results.Add(new(ScheduleMatch, "FAIL", "Không có báo giá để tính lịch thanh toán."));
            results.Add(new(PaymentCaps, "FAIL", "Không có lịch thanh toán để kiểm tra trần thu."));
        }
        else
        {
            try
            {
                await RequireDepositOffsetAsync(deal.LegalEntityId, deal.ProjectId, asOf, ct);
                var schedule = await ScheduleAsync(deal, q, asOf, ct);
                var same = deal.DepositsPaid == s.DepositsPaid && q.PaymentPlanTemplateId == s.PaymentPlanTemplateId
                           && Amounts(schedule.Items).SequenceEqual(Amounts(s.Schedule));
                results.Add(same
                    ? new(ScheduleMatch, "PASS", $"Lịch thanh toán {schedule.Items.Count} đợt khớp phiên bản (đã trừ cọc {deal.DepositsPaid:#,0} đ).")
                    : new(ScheduleMatch, "FAIL", "Lịch thanh toán tính lại (tiền cọc đã thu / mẫu lịch / quy tắc) khác phiên bản – lập phiên bản mới.",
                        JsonSerializer.Serialize(new { snapshotDeposits = s.DepositsPaid, depositsPaid = deal.DepositsPaid }, ContractSnapshot.Json)));
                results.Add(schedule.CapsPassed
                    ? new(PaymentCaps, "PASS", "Các mốc thu không vượt trần theo quy tắc COL_PAYMENT_CAPS.")
                    : new(PaymentCaps, "FAIL", "Lịch thanh toán vượt trần thu: " + string.Join(", ", schedule.Caps.Where(x => !x.Passed).Select(x => x.Code)),
                        JsonSerializer.Serialize(schedule.Caps, ContractSnapshot.Json)));
            }
            catch (AppException e)
            {
                results.Add(new(ScheduleMatch, "FAIL", $"{e.Code}: {e.Message}"));
                results.Add(new(PaymentCaps, "FAIL", "Không tính được lịch thanh toán để kiểm tra trần thu."));
            }
        }

        // 7. Sales gate of the subdivision opened for contracts (02 §4).
        var sub = await projects.GetSubdivisionAsync(deal.SubdivisionId, ct);
        results.Add(sub?.SalesGateLevel == "CONTRACT"
            ? new(SalesGateContract, "PASS", $"Phân khu {sub.SubdivisionCode} đã mở cổng ký hợp đồng.")
            : new(SalesGateContract, "FAIL", $"Phân khu chưa mở cổng ký hợp đồng (cổng hiện tại: {sub?.SalesGateLevel ?? "?"})."));

        // 8. The signer holds an active signing authority covering this contract.
        var auth = await authorities.CheckAsync(c.SignerUserId, c.LegalEntityId, SigningScopes.SaleContract, c.ContractValueIncVat, c.ProjectId, asOf, ct);
        results.Add(new(SigningAuthority, auth.Authorized ? "PASS" : "FAIL", auth.Message,
            auth.AuthorityId is null ? null : JsonSerializer.Serialize(new { auth.AuthorityId, auth.AuthorizationDocNo }, ContractSnapshot.Json)));

        // 9. Foreign buyers: rules on quotas and eligible projects are not configured (BQ-35) – never assumed.
        var foreign = infos.Where(i => i.IsForeigner).Select(i => i.CustomerCode).ToList();
        results.Add(foreign.Count == 0
            ? new(ForeignEligibility, "PASS", "Không có bên mua là người nước ngoài.")
            : new(ForeignEligibility, "FAIL", "Có bên tham gia là người nước ngoài: điều kiện sở hữu (hạn mức, dự án được phép) chưa được cấu hình (BQ-35).",
                Detail(foreign)));

        // 10. Template approved and effective on asOf; WARN when a newer approved version exists.
        var t = await FirstAsync<(long Id, string TemplateCode, int VersionNo, string Status, DateOnly EffectiveFrom, DateOnly? EffectiveTo)>("""
            SELECT Id, TemplateCode, VersionNo, Status, EffectiveFrom, EffectiveTo FROM ctr.ContractTemplate WHERE Id = @TemplateId AND IsDeleted = 0;
            """, new { c.TemplateId });
        if (t == default || t.Status != "APPROVED" || t.EffectiveFrom > asOf || t.EffectiveTo < asOf)
            results.Add(new(TemplateCurrent, "FAIL", $"Mẫu hợp đồng không còn được duyệt / không hiệu lực ngày {asOf:dd/MM/yyyy}."));
        else
        {
            var newer = await ScalarAsync<int?>("""
                SELECT MAX(VersionNo) FROM ctr.ContractTemplate
                WHERE TenantId = (SELECT TenantId FROM ctr.ContractTemplate WHERE Id = @Id) AND TemplateCode = @TemplateCode AND VersionNo > @VersionNo
                  AND Status = 'APPROVED' AND IsDeleted = 0 AND EffectiveFrom <= @asOf AND (EffectiveTo IS NULL OR EffectiveTo >= @asOf);
                """, new { t.Id, t.TemplateCode, t.VersionNo, asOf });
            results.Add(newer is null
                ? new(TemplateCurrent, "PASS", $"Mẫu {t.TemplateCode} v{t.VersionNo} đã duyệt, đang hiệu lực.")
                : new(TemplateCurrent, "WARN", $"Mẫu {t.TemplateCode} đã có phiên bản v{newer} mới hơn được duyệt."));
        }
        return results;
    }

    /// <summary>What must not change between the version and the signing: the amounts of each installment (due dates follow the signing date).</summary>
    internal static IEnumerable<(short, string, decimal, decimal, decimal)> Amounts(IEnumerable<ContractInstallment> items) =>
        items.Select(i => (i.SeqNo, i.Component, i.PrincipalExVat, i.Vat, i.AmountDue));

    private static string Detail(IEnumerable<string> customerCodes) => JsonSerializer.Serialize(new { customers = customerCodes.ToList() }, ContractSnapshot.Json);
}
