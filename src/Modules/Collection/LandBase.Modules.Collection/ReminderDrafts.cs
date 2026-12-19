using System.Globalization;
using LandBase.Modules.Collection.Contracts;
using LandBase.Modules.Contract.Contracts;
using LandBase.Modules.Project.Contracts;
using LandBase.Modules.Sales.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.AI.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Modules.Collection;

public sealed record ReminderDraftDto(long InstallmentId, string? ContractNo, string? TransactionNo, string InstallmentName, DateOnly DueDate,
    decimal AmountOutstanding, string Draft, string Status, string? Model, bool FallbackUsed, IReadOnlyList<string> Notices, string TraceId);

/// <summary>
/// "Soạn tin nhắc nợ" (ADR-072, AI level DRAFT): a polite Vietnamese payment reminder for one open installment the caller may see (assistant
/// permission + col.schedule.view, project scope – not visible ⇒ 404). Only system facts are sent (contract / transaction number, installment,
/// amount outstanding, due date, days past due) – no customer name, phone or other personal data. The text is returned to be copied into the
/// reminder / SMS flow; nothing is sent and the installment does not change (ReminderSentAt stays as it was). Late interest is never mentioned
/// (BQ-18). The draft is checked for the exact amount and due date; a draft that lacks them comes with a notice.
/// </summary>
public sealed class ReminderDraftService(IDbSession db, IPermissionChecker permissions, IProjectAccess access, ISalesTransactionDirectory deals,
    IContractDirectory contracts, IAiDrafter drafter, IClock clock) : RepositoryBase(db)
{
    public const string Feature = "DRAFT_COL_REMINDER";
    public const string Entity = "col.Installment";
    private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");

    internal const string Instructions = """
        Soạn một tin nhắn nhắc thanh toán lịch sự, ngắn gọn (tối đa khoảng 60 từ, phù hợp gửi SMS / Zalo) gửi khách hàng cho đợt thanh toán
        dưới đây. Nêu đúng số hợp đồng (hoặc số giao dịch nếu chưa có hợp đồng), tên đợt, số tiền còn phải thanh toán và ngày đến hạn đúng như
        dữ liệu (giữ nguyên cách viết số tiền và ngày). Nếu đã quá hạn thì nhắc nhẹ nhàng rằng khoản này đã đến hạn; không nêu lãi phạt, phí
        hay hậu quả pháp lý. Mời khách liên hệ bộ phận chăm sóc khách hàng nếu đã thanh toán hoặc cần hỗ trợ. Không đặt số tài khoản ngân hàng.
        """;

    public async Task<ReminderDraftDto> DraftAsync(long installmentId, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.AiAssistantUse);
        permissions.Ensure(CollectionPermissions.ScheduleView);
        var i = await FirstAsync<Row>("""
            SELECT i.Id, i.TransactionId, i.ProjectId, s.ContractId, i.InstallmentName, i.DueDate, i.AmountDue - i.AmountPaid - i.AmountWaived AS Outstanding, i.Status
            FROM col.Installment i JOIN col.PaymentSchedule s ON s.Id = i.ScheduleId
            WHERE i.Id = @installmentId AND i.IsDeleted = 0 AND s.IsDeleted = 0;
            """, new { installmentId });
        if (i is null || !(await access.ForPermissionAsync(CollectionPermissions.ScheduleView, ct)).Allows(i.ProjectId))
            throw new NotFoundException("Đợt thanh toán", installmentId);
        if (!InstallmentQueries.OpenStatuses.Contains(i.Status) || i.Outstanding <= 0)
            throw new BusinessRuleException("COL_INSTALLMENT_NOT_OPEN", "Đợt thanh toán đã thanh toán đủ, miễn hoặc hủy; không cần nhắc.");
        if (i.DueDate is not { } due)
            throw new BusinessRuleException("COL_INSTALLMENT_NO_DUE_DATE", "Đợt thanh toán chưa có ngày đến hạn; chưa soạn được tin nhắc.");

        var deal = await deals.GetAsync(i.TransactionId, ct);
        var transactionNo = deal?.TransactionNo ?? (await deals.NumbersAsync([i.TransactionId], ct)).GetValueOrDefault(i.TransactionId);
        var contractNo = i.ContractId is { } cid ? (await contracts.GetAsync(cid, ct))?.ContractNo : null;
        var amount = i.Outstanding.ToString("#,##0", Vi) + " đồng";
        var dueText = due.ToString("dd/MM/yyyy", Vi);
        var today = clock.BusinessToday;
        var facts = AiDraftSource.Of("col.installment", new
        {
            contractNo, transactionNo, installmentName = i.InstallmentName, amountOutstanding = amount, dueDate = dueText,
            overdue = due < today, daysPastDue = due < today ? today.DayNumber - due.DayNumber : 0,
        }, trusted: true);
        var d = await drafter.DraftAsync(new AiDraftRequest(Feature, Entity, i.Id, deal?.LegalEntityId, Instructions, [facts], DataClass.Confidential,
            MaxChars: 1000) { AgentCode = "COLLECTION" }, ct);

        var notices = d.Notices.ToList();
        if (d.Text.Length > 0 && (!d.Text.Contains(amount.Replace(" đồng", ""), StringComparison.Ordinal) || !d.Text.Contains(dueText, StringComparison.Ordinal)))
            notices.Add($"Bản nháp không nêu đúng số tiền {amount} hoặc ngày đến hạn {dueText} – hãy sửa trước khi dùng.");
        return new ReminderDraftDto(i.Id, contractNo, transactionNo, i.InstallmentName, due, i.Outstanding, d.Text, d.Status, d.Model, d.FallbackUsed,
            notices, d.TraceId);
    }

    private sealed record Row(long Id, long TransactionId, long ProjectId, long? ContractId, string InstallmentName, DateOnly? DueDate, decimal Outstanding,
        string Status);
}
