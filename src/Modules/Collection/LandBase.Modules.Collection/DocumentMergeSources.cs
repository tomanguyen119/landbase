using LandBase.Modules.Collection.Contracts;
using LandBase.Modules.Project.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Modules.Collection;

/// <summary>
/// Records of M12 that documents are generated from (ADR-085): one installment (Phiếu báo thanh toán) and one late-payment penalty notice
/// (Thông báo phạt chậm thanh toán). The caller's view permission and project scope apply (NOT_FOUND otherwise); nothing is changed – a notice
/// is not "issued" because a document was generated.
/// </summary>
internal sealed class CollectionDocumentSources(IDbSession db, IPermissionChecker permissions, IProjectAccess access) : RepositoryBase(db), IDocumentMergeSource
{
    public IReadOnlyCollection<string> DocumentTypes => [GeneratedDocumentTypes.PaymentNotice, GeneratedDocumentTypes.LatePenaltyNotice];

    public Task<DocumentMergeRecord> LoadAsync(string documentType, long recordId, CancellationToken ct = default) => documentType switch
    {
        GeneratedDocumentTypes.PaymentNotice => InstallmentAsync(recordId, ct),
        GeneratedDocumentTypes.LatePenaltyNotice => PenaltyNoticeAsync(recordId, ct),
        _ => throw new NotFoundException("Hồ sơ", recordId),
    };

    private async Task<DocumentMergeRecord> InstallmentAsync(long id, CancellationToken ct)
    {
        permissions.Ensure(CollectionPermissions.ScheduleView);
        var i = await FirstAsync<InstallmentRow>("""
            SELECT i.Id, i.LegalEntityId, i.ProjectId, i.TransactionId, i.SeqNo, i.InstallmentName, i.DueDate, i.AmountDue, i.AmountPaid, i.AmountWaived,
                   i.Status, s.ScheduleNo, i.DueTermText
            FROM col.Installment i JOIN col.PaymentSchedule s ON s.Id = i.ScheduleId
            WHERE i.Id = @id AND i.IsDeleted = 0;
            """, new { id });
        if (i is null || !(await access.ForPermissionAsync(CollectionPermissions.ScheduleView, ct)).Allows(i.ProjectId)) throw new NotFoundException("Đợt thanh toán", id);
        var outstanding = i.Status is "CANCELLED" or "WAIVED" ? 0m : Math.Max(0m, i.AmountDue - i.AmountPaid - i.AmountWaived);
        var values = new MergeValues
        {
            ["notice.scheduleNo"] = i.ScheduleNo, ["notice.seqNo"] = (int)i.SeqNo, ["notice.installmentName"] = i.InstallmentName,
            ["notice.dueDate"] = i.DueDate is { } d ? DateOnly.FromDateTime(d) : null, ["notice.amountDue"] = i.AmountDue, ["notice.amountPaid"] = i.AmountPaid,
            ["notice.outstanding"] = outstanding,
            // ADR-089: the date when known, otherwise when it falls due in the words of the signed contract.
            ["notice.dueTerm"] = i.DueDate is { } dd ? dd.ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture) : i.DueTermText,
        };
        return new DocumentMergeRecord(GeneratedDocumentTypes.PaymentNotice, id, i.LegalEntityId, i.ProjectId, i.TransactionId, "col.Installment",
            $"{i.ScheduleNo}/{i.SeqNo}", values, new Dictionary<string, IReadOnlyList<MergeValues>>());
    }

    private async Task<DocumentMergeRecord> PenaltyNoticeAsync(long id, CancellationToken ct)
    {
        permissions.Ensure(CollectionPermissions.PenaltyView);
        var n = await FirstAsync<NoticeRow>("""
            SELECT LegalEntityId, ProjectId, TransactionId, NoticeNo, PeriodTo, TotalAmount FROM col.PenaltyNotice WHERE Id = @id AND IsDeleted = 0;
            """, new { id });
        if (n is null || !(await access.ForPermissionAsync(CollectionPermissions.PenaltyView, ct)).Allows(n.ProjectId))
            throw new NotFoundException("Thông báo phạt", id);
        var lines = (await QueryAsync<(string InstallmentName, short SeqNo, DateTime PeriodFrom, DateTime PeriodTo, int AccrualDays, decimal OverdueAtPeriodEnd,
                decimal Amount)>("""
            SELECT i.InstallmentName, i.SeqNo, l.PeriodFrom, l.PeriodTo, l.AccrualDays, l.OverdueAtPeriodEnd, l.Amount
            FROM col.PenaltyNoticeLine l JOIN col.Installment i ON i.Id = l.InstallmentId
            WHERE l.NoticeId = @id ORDER BY i.SeqNo, l.Id;
            """, new { id }))
            .Select(l => new MergeValues
            {
                ["seqNo"] = (int)l.SeqNo, ["installmentName"] = l.InstallmentName, ["periodFrom"] = DateOnly.FromDateTime(l.PeriodFrom),
                ["periodTo"] = DateOnly.FromDateTime(l.PeriodTo), ["days"] = l.AccrualDays, ["overdueAmount"] = l.OverdueAtPeriodEnd, ["amount"] = l.Amount,
            }).ToList();
        var values = new MergeValues
        {
            ["penalty.noticeNo"] = n.NoticeNo, ["penalty.periodTo"] = DateOnly.FromDateTime(n.PeriodTo), ["penalty.totalAmount"] = n.TotalAmount,
        };
        return new DocumentMergeRecord(GeneratedDocumentTypes.LatePenaltyNotice, id, n.LegalEntityId, n.ProjectId, n.TransactionId, "col.PenaltyNotice",
            n.NoticeNo, values, new Dictionary<string, IReadOnlyList<MergeValues>> { ["penaltyLines"] = lines });
    }

    private sealed class NoticeRow
    {
        public long LegalEntityId { get; init; }
        public long ProjectId { get; init; }
        public long TransactionId { get; init; }
        public string NoticeNo { get; init; } = "";
        public DateTime PeriodTo { get; init; }
        public decimal TotalAmount { get; init; }
    }

    private sealed class InstallmentRow
    {
        public long Id { get; init; }
        public long LegalEntityId { get; init; }
        public long ProjectId { get; init; }
        public long TransactionId { get; init; }
        public short SeqNo { get; init; }
        public string InstallmentName { get; init; } = "";
        public DateTime? DueDate { get; init; }
        public decimal AmountDue { get; init; }
        public decimal AmountPaid { get; init; }
        public decimal AmountWaived { get; init; }
        public string Status { get; init; } = "";
        public string ScheduleNo { get; init; } = "";
        public string? DueTermText { get; init; }
    }
}
