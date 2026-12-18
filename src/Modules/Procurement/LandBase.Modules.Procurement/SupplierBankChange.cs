using LandBase.Modules.Procurement.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;
using Microsoft.Data.SqlClient;

namespace LandBase.Modules.Procurement;

public sealed record SupplierBankChangeRequest(string? BankName, string? BankAccountNo, string? BankAccountName, string? Reason);
public sealed record SupplierBankReviewRequest(string? Reason);
/// <param name="BankAccountNo">Full number only for holders of the request / approve permission (the reviewer must compare it); masked otherwise.</param>
public sealed record SupplierBankChangeDto(long Id, long SupplierId, string BankName, string BankAccountNo, string BankAccountName, string Reason,
    string Status, long? CreatedBy, DateTime CreatedAt, long? ReviewedBy, DateTime? ReviewedAt, string? ReviewReason);

/// <summary>
/// Supplier bank details (ADR-096, BQ-181 / BQ-140): a change is proposed (pur.supplier.bank.request) and applies only when another person approves
/// it (pur.supplier.bank.approve, critical, step-up). Segregation of duties: the approver is neither the requester nor anyone who created a portal
/// account of that supplier (a portal account creator could otherwise route the supplier's payments). One pending change per supplier. Every step
/// is audited; nothing is deleted (a request is rejected, not withdrawn).
/// </summary>
public sealed class SupplierBankChangeService(IDbSession db, ICurrentUser me, IPermissionChecker permissions, IAuditLog audit, IUserDirectory users,
    SupplierService suppliers) : RepositoryBase(db)
{
    public const string Entity = "pur.SupplierBankChange";

    private const string Select = """
        SELECT Id, SupplierId, BankName, BankAccountNo, BankAccountName, Reason, Status, CreatedBy, CreatedAt, ReviewedBy, ReviewedAt, ReviewReason
        FROM pur.SupplierBankChange
        """;

    public async Task<IReadOnlyList<SupplierBankChangeDto>> ListAsync(long supplierId, CancellationToken ct = default)
    {
        await suppliers.GetAsync(supplierId, ct);   // pur.supplier.view + visibility
        var rows = (await QueryAsync<SupplierBankChangeDto>(Select + " WHERE SupplierId = @supplierId AND IsDeleted = 0 ORDER BY Id DESC;",
            new { supplierId })).ToList();
        return permissions.Has(ProcurementPermissions.SupplierBankApprove) || permissions.Has(ProcurementPermissions.SupplierBankRequest)
            ? rows : rows.Select(r => r with { BankAccountNo = Mask(r.BankAccountNo) }).ToList();
    }

    public async Task<SupplierBankChangeDto> RequestAsync(long supplierId, SupplierBankChangeRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(ProcurementPermissions.SupplierBankRequest);
        var s = await suppliers.GetAsync(supplierId, ct);
        var bank = Input.Text(r.BankName, "bankName", 200);
        var account = (r.BankAccountNo ?? "").Replace(" ", "").Trim();
        if (!System.Text.RegularExpressions.Regex.IsMatch(account, "^[0-9A-Za-z]{4,50}$"))
            throw ValidationException.For("bankAccountNo", "Số tài khoản 4–50 ký tự chữ / số.");
        var holder = Input.Text(r.BankAccountName, "bankAccountName", 200);
        var reason = Input.Reason(r.Reason);
        var id = await Db.InTransactionAsync(async () =>
        {
            long newId;
            try
            {
                newId = await ScalarAsync<long>("""
                    INSERT INTO pur.SupplierBankChange (TenantId, LegalEntityId, SupplierId, BankName, BankAccountNo, BankAccountName, Reason, CreatedBy)
                    OUTPUT INSERTED.Id
                    VALUES (@TenantId, @LegalEntityId, @supplierId, @bank, @account, @holder, @reason, @UserId);
                    """, new { me.TenantId, s.LegalEntityId, supplierId, bank, account, holder, reason, me.UserId });
            }
            catch (SqlException e) when (e.Number is 2601 or 2627)
            {
                throw new ConflictException("Nhà cung cấp đang có một đề nghị đổi tài khoản chờ duyệt.", "PUR_BANK_CHANGE_PENDING");
            }
            await audit.WriteAsync("REQUEST_BANK_CHANGE", SupplierService.Entity, supplierId,
                after: new { changeId = newId, bank, account = Mask(account), holder, reason }, legalEntityId: s.LegalEntityId, ct: ct);
            await audit.WriteAsync("CREATE", Entity, newId, after: new { supplierId, bank, account = Mask(account), holder, reason },
                legalEntityId: s.LegalEntityId, ct: ct);
            return newId;
        }, ct: ct);
        return await GetAsync(id);
    }

    public async Task<SupplierBankChangeDto> ApproveAsync(long id, CancellationToken ct = default)
    {
        permissions.Ensure(ProcurementPermissions.SupplierBankApprove);
        var c = await PendingAsync(id, ct);
        if (c.CreatedBy == me.UserId)
            throw new BusinessRuleException("SOD_VIOLATION", "Người đề nghị đổi tài khoản ngân hàng không tự duyệt (4 mắt).");
        if ((await users.PortalAccountCreatorsAsync("VENDOR", c.SupplierId, ct)).Contains(me.UserId))
            throw new BusinessRuleException("SOD_PORTAL_ACCOUNT_CREATOR",
                "Bạn đã tạo tài khoản cổng nhà cung cấp cho nhà cung cấp này nên không được duyệt đổi tài khoản ngân hàng của họ (tách bạch nhiệm vụ).");
        var s = await suppliers.GetAsync(c.SupplierId, ct);
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE pur.SupplierBankChange SET Status = 'APPROVED', ReviewedBy = @UserId, ReviewedAt = SYSUTCDATETIME(), UpdatedAt = SYSUTCDATETIME(),
                        UpdatedBy = @UserId
                    WHERE Id = @id AND Status = 'PENDING' AND IsDeleted = 0;
                    """, new { me.UserId, id }) == 0)
                throw new ConcurrencyConflictException();
            var before = await FirstAsync<(string? BankName, string? BankAccountNo, string? BankAccountName)>(
                "SELECT BankName, BankAccountNo, BankAccountName FROM pur.Supplier WITH (UPDLOCK) WHERE Id = @SupplierId;", new { c.SupplierId });
            await ExecAsync("""
                UPDATE pur.Supplier SET BankName = @BankName, BankAccountNo = @BankAccountNo, BankAccountName = @BankAccountName, BankChangedAt = SYSUTCDATETIME(),
                    UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                WHERE Id = @SupplierId;
                """, new { c.BankName, c.BankAccountNo, c.BankAccountName, me.UserId, c.SupplierId });
            await audit.WriteAsync("APPROVE", Entity, id, before: new { Status = "PENDING" }, after: new { Status = "APPROVED" }, legalEntityId: s.LegalEntityId,
                ct: ct);
            await audit.WriteAsync("BANK_CHANGE", SupplierService.Entity, c.SupplierId,
                before: new { before.BankName, account = before.BankAccountNo is null ? null : Mask(before.BankAccountNo), before.BankAccountName },
                after: new { c.BankName, account = Mask(c.BankAccountNo), c.BankAccountName, changeId = id, requestedBy = c.CreatedBy },
                legalEntityId: s.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(id);
    }

    public async Task<SupplierBankChangeDto> RejectAsync(long id, SupplierBankReviewRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(ProcurementPermissions.SupplierBankApprove);
        var reason = Input.Reason(r.Reason);
        var c = await PendingAsync(id, ct);
        if (c.CreatedBy == me.UserId) throw new BusinessRuleException("SOD_VIOLATION", "Người đề nghị không tự xét đề nghị của mình.");
        var s = await suppliers.GetAsync(c.SupplierId, ct);
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE pur.SupplierBankChange SET Status = 'REJECTED', ReviewedBy = @UserId, ReviewedAt = SYSUTCDATETIME(), ReviewReason = @reason,
                        UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = 'PENDING' AND IsDeleted = 0;
                    """, new { me.UserId, reason, id }) == 0)
                throw new ConcurrencyConflictException();
            await audit.WriteAsync("REJECT", Entity, id, before: new { Status = "PENDING" }, after: new { Status = "REJECTED", reason },
                legalEntityId: s.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(id);
    }

    private async Task<SupplierBankChangeDto> PendingAsync(long id, CancellationToken ct)
    {
        var c = await FirstAsync<SupplierBankChangeDto>(Select + " WHERE Id = @id AND IsDeleted = 0;", new { id })
                ?? throw new NotFoundException("Đề nghị đổi tài khoản", id);
        await suppliers.GetAsync(c.SupplierId, ct);
        if (c.Status != "PENDING") throw new BusinessRuleException("INVALID_TRANSITION", "Đề nghị đã được xét.");
        return c;
    }

    private async Task<SupplierBankChangeDto> GetAsync(long id) =>
        await FirstAsync<SupplierBankChangeDto>(Select + " WHERE Id = @id;", new { id }) ?? throw new NotFoundException("Đề nghị đổi tài khoản", id);

    internal static string Mask(string account) => account.Length <= 4 ? account : new string('*', account.Length - 4) + account[^4..];
}
