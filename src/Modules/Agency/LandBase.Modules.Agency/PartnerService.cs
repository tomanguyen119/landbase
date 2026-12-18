using System.Text.RegularExpressions;
using LandBase.Modules.Agency.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;
using Microsoft.Data.SqlClient;

namespace LandBase.Modules.Agency;

public sealed record PartnerRequest(string? PartnerCode, string? PartnerName, string? TaxCode, string? Address, string? Representative, string? ContactPhone,
    string? ContactEmail, string? RowVersion = null);
public sealed record PartnerActionRequest(string? RowVersion, string? Reason = null);
public sealed record PartnerDto(long Id, string PartnerCode, string PartnerName, string TaxCode, string? Address, string? Representative, string? ContactPhone,
    string? ContactEmail, string Status, long? ActivatedBy, DateTime? ActivatedAt, string? StatusReason, long? CreatedBy, DateTime CreatedAt,
    int ActiveContracts, string RowVersion);

/// <summary>
/// Agency partners of M10 (ADR-024). A partner is registered as DRAFT and activated by a person other than its author (step-up); only an ACTIVE
/// partner gets an active distribution contract. The tax code is fixed once activated; a terminated partner stays on record.
/// </summary>
public sealed partial class PartnerService(IDbSession db, ICurrentUser me, IPermissionChecker permissions, IAuditLog audit) : RepositoryBase(db)
{
    public const string Entity = "agy.AgencyPartner";
    public static readonly string[] Statuses = ["DRAFT", "ACTIVE", "SUSPENDED", "TERMINATED"];

    public async Task<PartnerDto> CreateAsync(PartnerRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(AgencyPermissions.PartnerManage);
        var code = Input.Code(r.PartnerCode, "partnerCode");
        var v = Validate(r);
        var id = await Db.InTransactionAsync(async () =>
        {
            long newId;
            try
            {
                newId = await ScalarAsync<long>("""
                    INSERT INTO agy.AgencyPartner (TenantId, PartnerCode, PartnerName, TaxCode, Address, Representative, ContactPhone, ContactEmail, Status, CreatedBy)
                    OUTPUT INSERTED.Id
                    VALUES (@TenantId, @code, @Name, @TaxCode, @Address, @Representative, @Phone, @Email, 'DRAFT', @UserId);
                    """, new { me.TenantId, code, v.Name, v.TaxCode, v.Address, v.Representative, v.Phone, v.Email, me.UserId });
            }
            catch (SqlException e) when (e.Number is 2601 or 2627)
            {
                throw new ConflictException("Mã đối tác hoặc mã số thuế đã tồn tại.", "AGY_PARTNER_EXISTS");
            }
            await audit.WriteAsync("CREATE", Entity, newId, after: new { code, v.Name, v.TaxCode }, ct: ct);
            return newId;
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    /// <summary>Contact details change at any time; the name and tax code only while DRAFT.</summary>
    public async Task<PartnerDto> UpdateAsync(long id, PartnerRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(AgencyPermissions.PartnerManage);
        var rv = Input.RowVersion(r.RowVersion);
        var p = await LoadAsync(id);
        if (p.Status == "TERMINATED") throw new BusinessRuleException("AGY_PARTNER_TERMINATED", "Đối tác đã chấm dứt.");
        var v = Validate(r);
        if (p.Status != "DRAFT" && (v.TaxCode != p.TaxCode || v.Name != p.PartnerName))
            throw new BusinessRuleException("AGY_PARTNER_LOCKED", "Tên và mã số thuế chỉ sửa khi đối tác còn nháp.");
        await Db.InTransactionAsync(async () =>
        {
            try
            {
                if (await ExecAsync("""
                        UPDATE agy.AgencyPartner SET PartnerName = @Name, TaxCode = @TaxCode, Address = @Address, Representative = @Representative,
                            ContactPhone = @Phone, ContactEmail = @Email, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                        WHERE Id = @id AND RowVersion = @rv;
                        """, new { v.Name, v.TaxCode, v.Address, v.Representative, v.Phone, v.Email, me.UserId, id, rv }) == 0)
                    throw new ConcurrencyConflictException();
            }
            catch (SqlException e) when (e.Number is 2601 or 2627)
            {
                throw new ConflictException("Mã số thuế đã thuộc đối tác khác.", "AGY_PARTNER_EXISTS");
            }
            await audit.WriteAsync("UPDATE", Entity, id, before: new { p.PartnerName, p.TaxCode, p.ContactPhone, p.ContactEmail },
                after: new { v.Name, v.TaxCode, v.Phone, v.Email }, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    /// <summary>DRAFT → ACTIVE (first activation) or SUSPENDED → ACTIVE (reinstatement); never by the partner's author.</summary>
    public Task<PartnerDto> ActivateAsync(long id, PartnerActionRequest r, CancellationToken ct = default) =>
        StepAsync(id, r, ["DRAFT", "SUSPENDED"], "ACTIVE", "ACTIVATE", reasonRequired: false, ct);

    public Task<PartnerDto> SuspendAsync(long id, PartnerActionRequest r, CancellationToken ct = default) =>
        StepAsync(id, r, ["ACTIVE"], "SUSPENDED", "SUSPEND", reasonRequired: true, ct);

    public Task<PartnerDto> TerminateAsync(long id, PartnerActionRequest r, CancellationToken ct = default) =>
        StepAsync(id, r, ["ACTIVE", "SUSPENDED"], "TERMINATED", "TERMINATE", reasonRequired: true, ct);

    private async Task<PartnerDto> StepAsync(long id, PartnerActionRequest r, string[] from, string to, string action, bool reasonRequired, CancellationToken ct)
    {
        permissions.Ensure(AgencyPermissions.PartnerActivate);
        var rv = Input.RowVersion(r.RowVersion);
        var reason = reasonRequired ? Input.Reason(r.Reason) : Input.Optional(r.Reason, "reason", 1000);
        var p = await LoadAsync(id);
        if (!from.Contains(p.Status)) throw new BusinessRuleException("INVALID_TRANSITION", $"Không thể chuyển đối tác từ {p.Status} sang {to}.");
        if (to == "ACTIVE" && p.CreatedBy == me.UserId)
            throw new BusinessRuleException("SOD_VIOLATION", "Người đăng ký đối tác không tự kích hoạt (4 mắt).");
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE agy.AgencyPartner SET Status = @to, StatusReason = CASE WHEN @to = 'ACTIVE' THEN StatusReason ELSE @reason END,
                        ActivatedBy = CASE WHEN ActivatedBy IS NULL AND @to = 'ACTIVE' THEN @UserId ELSE ActivatedBy END,
                        ActivatedAt = CASE WHEN ActivatedAt IS NULL AND @to = 'ACTIVE' THEN SYSUTCDATETIME() ELSE ActivatedAt END,
                        UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = @Status AND RowVersion = @rv;
                    """, new { to, reason, me.UserId, id, p.Status, rv }) == 0)
                throw new ConcurrencyConflictException();
            await audit.WriteAsync(action, Entity, id, before: new { p.Status }, after: new { Status = to, reason }, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    public async Task<PartnerDto> GetAsync(long id, CancellationToken ct = default)
    {
        permissions.Ensure(AgencyPermissions.PartnerView);
        return Map(await LoadAsync(id));
    }

    public async Task<PagedResult<PartnerDto>> ListAsync(string? status, string? q, int page = 1, int pageSize = 50, CancellationToken ct = default)
    {
        permissions.Ensure(AgencyPermissions.PartnerView);
        page = Math.Max(1, page);
        var size = Math.Clamp(pageSize, 1, 200);
        var prm = new { status = Input.OptionalOneOf(status, "status", Statuses), q = string.IsNullOrWhiteSpace(q) ? null : $"%{q.Trim()}%", skip = (page - 1) * size, size };
        const string where = """
            WHERE p.IsDeleted = 0 AND (@status IS NULL OR p.Status = @status)
              AND (@q IS NULL OR p.PartnerCode LIKE @q OR p.PartnerName LIKE @q OR p.TaxCode LIKE @q)
            """;
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) FROM agy.AgencyPartner p {where};", prm);
        var rows = await QueryAsync<Row>($"{Select} {where} ORDER BY p.PartnerCode OFFSET @skip ROWS FETCH NEXT @size ROWS ONLY;", prm);
        return new PagedResult<PartnerDto>(rows.Select(Map).ToList(), page, size, total);
    }

    internal async Task<Row> LoadAsync(long id) =>
        await FirstAsync<Row>($"{Select} WHERE p.Id = @id AND p.IsDeleted = 0;", new { id }) ?? throw new NotFoundException("Đối tác đại lý", id);

    private static (string Name, string TaxCode, string? Address, string? Representative, string? Phone, string? Email) Validate(PartnerRequest r)
    {
        var tax = (r.TaxCode ?? "").Trim();
        if (!TaxCodePattern().IsMatch(tax)) throw ValidationException.For("taxCode", "Mã số thuế 10 số hoặc 10 số-3 số.");
        var email = Input.Optional(r.ContactEmail, "contactEmail", 255);
        if (email is not null && !email.Contains('@')) throw ValidationException.For("contactEmail", "Email không hợp lệ.");
        return (Input.Text(r.PartnerName, "partnerName", 255), tax, Input.Optional(r.Address, "address", 500), Input.Optional(r.Representative, "representative", 255),
            Input.Optional(r.ContactPhone, "contactPhone", 30), email);
    }

    private static PartnerDto Map(Row p) => new(p.Id, p.PartnerCode, p.PartnerName, p.TaxCode, p.Address, p.Representative, p.ContactPhone, p.ContactEmail,
        p.Status, p.ActivatedBy, p.ActivatedAt, p.StatusReason, p.CreatedBy, p.CreatedAt, p.ActiveContracts, Convert.ToBase64String(p.RowVersion));

    private const string Select = """
        SELECT p.Id, p.PartnerCode, p.PartnerName, p.TaxCode, p.Address, p.Representative, p.ContactPhone, p.ContactEmail, p.Status, p.ActivatedBy,
               p.ActivatedAt, p.StatusReason, p.CreatedBy, p.CreatedAt,
               (SELECT COUNT(*) FROM agy.AgencyContract c WHERE c.PartnerId = p.Id AND c.Status = 'ACTIVE' AND c.IsDeleted = 0) AS ActiveContracts,
               p.RowVersion
        FROM agy.AgencyPartner p
        """;

    internal sealed record Row(long Id, string PartnerCode, string PartnerName, string TaxCode, string? Address, string? Representative, string? ContactPhone,
        string? ContactEmail, string Status, long? ActivatedBy, DateTime? ActivatedAt, string? StatusReason, long? CreatedBy, DateTime CreatedAt,
        int ActiveContracts, byte[] RowVersion);

    [GeneratedRegex(@"^\d{10}(-\d{3})?$")]
    private static partial Regex TaxCodePattern();
}
