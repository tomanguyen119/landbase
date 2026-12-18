using LandBase.Modules.Agency.Commission;
using LandBase.Modules.Agency.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Modules.Agency;

public sealed record PayeeTaxProfileRequest(string? PayeeType, string? EmployeeCode, long? IdentityDocumentId, long? PitCommitmentDocumentId,
    short? PitCommitmentYear, bool? AcknowledgeLegalWarning, string? RowVersion);
public sealed record PayeeTaxProfileDto(long PartnerId, string PartnerCode, string PartnerName, string TaxCode, string? PayeeType, string? EmployeeCode,
    long? IdentityDocumentId, long? PitCommitmentDocumentId, short? PitCommitmentYear, long? UpdatedBy, DateTime? UpdatedAt, string? LegalWarning,
    string RowVersion);

/// <summary>
/// Payee tax profile of an agency partner (ADR-080): who receives the commission decides the tax treatment – DOANH_NGHIEP (VAT invoice, the default
/// under the 2023 Real Estate Business Law), CA_NHAN (PIT withheld unless a valid commitment for the year is on file) or NHAN_VIEN (salary income,
/// exported to HROnline, never paid here). No personal identifier is stored in a column: a person's ID / tax registration is a PII document
/// (doc, access-controlled) or stays in CRM's encrypted fields; the partner keeps only document links and an internal employee code.
/// </summary>
public sealed class PayeeTaxProfileService(IDbSession db, ICurrentUser me, IPermissionChecker permissions, IDocumentDirectory documents, IAuditLog audit,
    IClock clock) : RepositoryBase(db)
{
    public const string IndividualWarning =
        "Luật Kinh doanh bất động sản 2023: kinh doanh dịch vụ môi giới bất động sản phải thành lập doanh nghiệp; cá nhân môi giới hành nghề trong doanh " +
        "nghiệp môi giới. Chỉ dùng loại CA_NHAN cho khoản chi không phải dịch vụ môi giới chuyên nghiệp (ví dụ thưởng giới thiệu) – Pháp chế / KTT xác nhận.";
    private static readonly string[] PersonalDocs = ["PII", "LEGAL_CONFIDENTIAL"];

    public async Task<PayeeTaxProfileDto> GetAsync(long partnerId, CancellationToken ct = default)
    {
        permissions.Ensure(AgencyPermissions.PartnerView);
        return Map(await LoadAsync(partnerId));
    }

    public async Task<PayeeTaxProfileDto> UpdateAsync(long partnerId, PayeeTaxProfileRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(AgencyPermissions.PartnerManage);
        var rv = Input.RowVersion(r.RowVersion);
        var p = await LoadAsync(partnerId);
        if (p.Status == "TERMINATED") throw new BusinessRuleException("AGY_PARTNER_TERMINATED", "Đối tác đã chấm dứt.");
        var type = Input.OneOf(r.PayeeType, "payeeType", CommissionTax.PayeeTypes);
        string? employeeCode = null;
        long? identity = null, commitment = null;
        short? year = null;
        switch (type)
        {
            case "NHAN_VIEN":
                employeeCode = Input.Code(r.EmployeeCode, "employeeCode");
                break;
            case "CA_NHAN":
                if (r.AcknowledgeLegalWarning != true)
                    throw ValidationException.For("acknowledgeLegalWarning", "Xác nhận đã đọc cảnh báo pháp lý về người nhận là cá nhân.");
                identity = await PersonalDocumentAsync(Input.Required(r.IdentityDocumentId, "identityDocumentId"), "identityDocumentId", ct);
                if (r.PitCommitmentDocumentId is not null || r.PitCommitmentYear is not null)
                {
                    commitment = await PersonalDocumentAsync(Input.Required(r.PitCommitmentDocumentId, "pitCommitmentDocumentId"), "pitCommitmentDocumentId", ct);
                    year = Input.Required(r.PitCommitmentYear, "pitCommitmentYear");
                    if (year < 2000 || year > clock.BusinessToday.Year + 1) throw ValidationException.For("pitCommitmentYear", "Năm cam kết không hợp lệ.");
                }
                break;
        }
        if (type != "NHAN_VIEN" && !string.IsNullOrWhiteSpace(r.EmployeeCode))
            throw ValidationException.For("employeeCode", "Mã nhân viên chỉ dùng cho người nhận là nhân viên.");
        if (type == "DOANH_NGHIEP" && (r.IdentityDocumentId is not null || r.PitCommitmentDocumentId is not null))
            throw ValidationException.For("payeeType", "Doanh nghiệp không có giấy tờ cá nhân / cam kết TNCN.");
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE agy.AgencyPartner SET PayeeType = @type, EmployeeCode = @employeeCode, IdentityDocumentId = @identity,
                        PitCommitmentDocumentId = @commitment, PitCommitmentYear = @year, TaxProfileUpdatedBy = @UserId, TaxProfileUpdatedAt = SYSUTCDATETIME(),
                        UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @partnerId AND RowVersion = @rv;
                    """, new { type, employeeCode, identity, commitment, year, me.UserId, partnerId, rv }) == 0)
                throw new ConcurrencyConflictException();
            // Document ids only – never the content of the personal documents.
            await audit.WriteAsync("TAX_PROFILE", PartnerService.Entity, partnerId,
                before: new { p.PayeeType, p.EmployeeCode, p.IdentityDocumentId, p.PitCommitmentDocumentId, p.PitCommitmentYear },
                after: new { PayeeType = type, EmployeeCode = employeeCode, IdentityDocumentId = identity, PitCommitmentDocumentId = commitment, PitCommitmentYear = year },
                ct: ct);
        }, ct: ct);
        return Map(await LoadAsync(partnerId));
    }

    private async Task<long> PersonalDocumentAsync(long id, string field, CancellationToken ct)
    {
        var d = await documents.GetAsync(id, ct);
        if (d is null || !me.LegalEntityIds.Contains(d.LegalEntityId)) throw ValidationException.For(field, "Tài liệu không tồn tại hoặc không thuộc pháp nhân.");
        if (!PersonalDocs.Contains(d.Confidentiality))
            throw ValidationException.For(field, "Giấy tờ cá nhân phải lưu ở mức bảo mật PII hoặc pháp lý mật.");
        return id;
    }

    private async Task<Row> LoadAsync(long id) => await FirstAsync<Row>("""
        SELECT Id, PartnerCode, PartnerName, TaxCode, Status, PayeeType, EmployeeCode, IdentityDocumentId, PitCommitmentDocumentId, PitCommitmentYear,
               TaxProfileUpdatedBy, TaxProfileUpdatedAt, RowVersion
        FROM agy.AgencyPartner WHERE Id = @id AND IsDeleted = 0;
        """, new { id }) ?? throw new NotFoundException("Đối tác đại lý", id);

    private static PayeeTaxProfileDto Map(Row p) => new(p.Id, p.PartnerCode, p.PartnerName, p.TaxCode, p.PayeeType, p.EmployeeCode, p.IdentityDocumentId,
        p.PitCommitmentDocumentId, p.PitCommitmentYear, p.TaxProfileUpdatedBy, p.TaxProfileUpdatedAt, p.PayeeType == "CA_NHAN" ? IndividualWarning : null,
        Convert.ToBase64String(p.RowVersion));

    private sealed record Row(long Id, string PartnerCode, string PartnerName, string TaxCode, string Status, string? PayeeType, string? EmployeeCode,
        long? IdentityDocumentId, long? PitCommitmentDocumentId, short? PitCommitmentYear, long? TaxProfileUpdatedBy, DateTime? TaxProfileUpdatedAt,
        byte[] RowVersion);
}
