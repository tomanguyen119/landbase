using LandBase.Modules.Procurement.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;
using Microsoft.Data.SqlClient;

namespace LandBase.Modules.Procurement;

public sealed record SupplierRequest(long? LegalEntityId, string? SupplierCode, string? SupplierName, string? TaxCode, string? Address, string? ContactName,
    string? ContactPhone, string? Email, string? Note, string? RowVersion = null);
public sealed record SupplierStatusRequest(string? RowVersion, string? Reason = null);
public sealed record SupplierDto(long Id, long LegalEntityId, string SupplierCode, string SupplierName, string? TaxCode, string? Address, string? ContactName,
    string? ContactPhone, string? Email, string? Note, string Status, string? StatusReason, DateTime CreatedAt, string RowVersion,
    string? BankName = null, string? BankAccountNoMasked = null, string? BankAccountName = null, DateTime? BankChangedAt = null);

/// <summary>Suppliers of a legal entity (ADR-031). A BLOCKED supplier gets no new order issued; bank details change only through
/// <see cref="SupplierBankChangeService"/> (ADR-096, request + another person's approval).</summary>
public sealed class SupplierService(IDbSession db, ICurrentUser me, IPermissionChecker permissions, IAuditLog audit) : RepositoryBase(db)
{
    public const string Entity = "pur.Supplier";
    private const string Select = """
        SELECT Id, LegalEntityId, SupplierCode, SupplierName, TaxCode, Address, ContactName, ContactPhone, Email, Note, Status, StatusReason, CreatedAt,
               CONVERT(varchar(20), CAST(RowVersion AS bigint)) AS RowVersion, BankName,
               CASE WHEN BankAccountNo IS NULL THEN NULL ELSE REPLICATE('*', CASE WHEN LEN(BankAccountNo) > 4 THEN LEN(BankAccountNo) - 4 ELSE 0 END)
                    + RIGHT(BankAccountNo, 4) END AS BankAccountNoMasked, BankAccountName, BankChangedAt
        FROM pur.Supplier
        """;

    public async Task<IReadOnlyList<SupplierDto>> ListAsync(string? q, string? status, CancellationToken ct = default)
    {
        permissions.Ensure(ProcurementPermissions.SupplierView);
        return (await QueryAsync<SupplierDto>(Select + "\n" + """
             WHERE IsDeleted = 0 AND (@status IS NULL OR Status = @status)
               AND (@q IS NULL OR SupplierCode LIKE @q OR SupplierName LIKE @q OR TaxCode LIKE @q)
             ORDER BY SupplierName;
            """, new { q = Like(q), status = Input.OptionalOneOf(status, "status", ["ACTIVE", "BLOCKED"]) })).ToList();
    }

    public async Task<SupplierDto> GetAsync(long id, CancellationToken ct = default)
    {
        permissions.Ensure(ProcurementPermissions.SupplierView);
        return await FirstAsync<SupplierDto>(Select + " WHERE Id = @id AND IsDeleted = 0;", new { id }) ?? throw new NotFoundException("Nhà cung cấp", id);
    }

    public async Task<SupplierDto> CreateAsync(SupplierRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(ProcurementPermissions.SupplierManage);
        var le = r.LegalEntityId is { } x
            ? me.LegalEntityIds.Contains(x) ? x : throw new AccessDeniedException("LEGAL_ENTITY_FORBIDDEN", "Pháp nhân không thuộc ngữ cảnh làm việc.")
            : me.LegalEntityIds.Count == 1 ? me.LegalEntityIds[0] : throw ValidationException.For("legalEntityId", "Chọn pháp nhân.");
        var code = Input.Code(r.SupplierCode, "supplierCode");
        var v = Validate(r);
        var id = await Db.InTransactionAsync(async () =>
        {
            long newId;
            try
            {
                newId = await ScalarAsync<long>("""
                    INSERT INTO pur.Supplier (TenantId, LegalEntityId, SupplierCode, SupplierName, TaxCode, Address, ContactName, ContactPhone, Email, Note, CreatedBy)
                    OUTPUT INSERTED.Id
                    VALUES (@TenantId, @le, @code, @Name, @Tax, @Address, @Contact, @Phone, @Email, @Note, @UserId);
                    """, new { me.TenantId, le, code, v.Name, v.Tax, v.Address, v.Contact, v.Phone, v.Email, v.Note, me.UserId });
            }
            catch (SqlException e) when (e.Number is 2601 or 2627)
            {
                throw new ConflictException("Mã nhà cung cấp hoặc mã số thuế đã tồn tại.", "PUR_SUPPLIER_EXISTS");
            }
            await audit.WriteAsync("CREATE", Entity, newId, after: new { code, v.Name, v.Tax }, legalEntityId: le, ct: ct);
            return newId;
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    public async Task<SupplierDto> UpdateAsync(long id, SupplierRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(ProcurementPermissions.SupplierManage);
        var rv = RowVersion(r.RowVersion);
        var s = await GetAsync(id, ct);
        var v = Validate(r);
        await Db.InTransactionAsync(async () =>
        {
            try
            {
                if (await ExecAsync("""
                        UPDATE pur.Supplier SET SupplierName = @Name, TaxCode = @Tax, Address = @Address, ContactName = @Contact, ContactPhone = @Phone,
                            Email = @Email, Note = @Note, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                        WHERE Id = @id AND CAST(RowVersion AS bigint) = @rv;
                        """, new { v.Name, v.Tax, v.Address, v.Contact, v.Phone, v.Email, v.Note, me.UserId, id, rv }) == 0)
                    throw new ConcurrencyConflictException();
            }
            catch (SqlException e) when (e.Number is 2601 or 2627)
            {
                throw new ConflictException("Mã số thuế đã thuộc nhà cung cấp khác.", "PUR_SUPPLIER_EXISTS");
            }
            await audit.WriteAsync("UPDATE", Entity, id, before: new { s.SupplierName, s.TaxCode, s.ContactPhone }, after: new { v.Name, v.Tax, v.Phone },
                legalEntityId: s.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    public Task<SupplierDto> BlockAsync(long id, SupplierStatusRequest r, CancellationToken ct = default) => SetStatusAsync(id, r, "BLOCKED", ct);
    public Task<SupplierDto> UnblockAsync(long id, SupplierStatusRequest r, CancellationToken ct = default) => SetStatusAsync(id, r, "ACTIVE", ct);

    private async Task<SupplierDto> SetStatusAsync(long id, SupplierStatusRequest r, string to, CancellationToken ct)
    {
        permissions.Ensure(ProcurementPermissions.SupplierManage);
        var rv = RowVersion(r.RowVersion);
        var reason = to == "BLOCKED" ? Input.Reason(r.Reason) : Input.Optional(r.Reason, "reason", 1000);
        var s = await GetAsync(id, ct);
        if (s.Status == to) throw new BusinessRuleException("INVALID_TRANSITION", "Nhà cung cấp đã ở trạng thái này.");
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE pur.Supplier SET Status = @to, StatusReason = @reason, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND CAST(RowVersion AS bigint) = @rv;
                    """, new { to, reason, me.UserId, id, rv }) == 0)
                throw new ConcurrencyConflictException();
            await audit.WriteAsync(to == "BLOCKED" ? "BLOCK" : "UNBLOCK", Entity, id, before: new { s.Status }, after: new { Status = to, reason },
                legalEntityId: s.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    private static (string Name, string? Tax, string? Address, string? Contact, string? Phone, string? Email, string? Note) Validate(SupplierRequest r)
    {
        var tax = Input.Optional(r.TaxCode, "taxCode", 14);
        if (tax is not null && !System.Text.RegularExpressions.Regex.IsMatch(tax, "^[0-9]{10}(-[0-9]{3})?$"))
            throw ValidationException.For("taxCode", "Mã số thuế 10 số (chi nhánh: 10 số - 3 số).");
        var email = Input.Optional(r.Email, "email", 255);
        if (email is not null && !email.Contains('@')) throw ValidationException.For("email", "Email không hợp lệ.");
        return (Input.Text(r.SupplierName, "supplierName", 255), tax, Input.Optional(r.Address, "address", 500), Input.Optional(r.ContactName, "contactName", 255),
            Input.Optional(r.ContactPhone, "contactPhone", 50), email, Input.Optional(r.Note, "note", 1000));
    }

    internal static long RowVersion(string? value) =>
        long.TryParse(value, out var v) ? v : string.IsNullOrWhiteSpace(value) ? throw new RowVersionRequiredException()
            : throw ValidationException.For("rowVersion", "rowVersion không hợp lệ.");
}
