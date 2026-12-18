using System.Globalization;
using LandBase.Modules.Handover.Contracts;
using LandBase.Modules.Project.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Modules.Handover;

/// <summary>
/// The handover item documents are generated from (ADR-085): Thông báo bàn giao (appointment) and Biên bản bàn giao (from the signed minutes when
/// there are some, otherwise blank lines to fill in by hand). Read only – generating the minutes does not sign them, and generating the notice
/// does not record it as sent (the notice step keeps its own evidence, ADR-022).
/// </summary>
internal sealed class HandoverDocumentSources(IDbSession db, IPermissionChecker permissions, IProjectAccess access) : RepositoryBase(db), IDocumentMergeSource
{
    private static readonly TimeZoneInfo Vn = TimeZoneInfo.CreateCustomTimeZone("ICT", TimeSpan.FromHours(7), "ICT", "ICT");

    public IReadOnlyCollection<string> DocumentTypes => [GeneratedDocumentTypes.HandoverNotice, GeneratedDocumentTypes.HandoverMinutes];

    public async Task<DocumentMergeRecord> LoadAsync(string documentType, long recordId, CancellationToken ct = default)
    {
        if (!DocumentTypes.Contains(documentType)) throw new NotFoundException("Hồ sơ", recordId);
        permissions.Ensure(HandoverPermissions.PlanView);
        var i = await FirstAsync<ItemRow>("""
            SELECT i.Id, i.LegalEntityId, i.ProjectId, i.TransactionId, i.AttemptNo, i.PlannedDate, i.AppointmentAt, i.AppointmentLocation,
                   p.PlanNo, p.PlanName
            FROM hdo.HandoverItem i JOIN hdo.HandoverPlan p ON p.Id = i.PlanId
            WHERE i.Id = @recordId AND i.IsDeleted = 0;
            """, new { recordId });
        if (i is null || !(await access.ForPermissionAsync(HandoverPermissions.PlanView, ct)).Allows(i.ProjectId)) throw new NotFoundException("Căn bàn giao", recordId);
        var appointment = i.AppointmentAt is { } at ? TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(at, DateTimeKind.Utc), Vn) : (DateTime?)null;
        var values = new MergeValues
        {
            ["handover.planNo"] = i.PlanNo, ["handover.planName"] = i.PlanName, ["handover.attemptNo"] = (int)i.AttemptNo,
            ["handover.plannedDate"] = i.PlannedDate is { } pd ? DateOnly.FromDateTime(pd) : null,
            ["handover.appointmentDate"] = appointment is { } a ? DateOnly.FromDateTime(a) : null,
            ["handover.appointmentTime"] = appointment?.ToString("HH:mm", CultureInfo.InvariantCulture),
            ["handover.location"] = i.AppointmentLocation,
        };
        var m = await FirstAsync<MinutesRow>("""
            SELECT TOP (1) MinutesNo, HandoverDate, HandoverAreaM2, ElectricMeterReading, WaterMeterReading, KeysCount, AccessCardsCount
            FROM hdo.HandoverMinutes WHERE ItemId = @recordId AND Status = 'SIGNED' AND IsDeleted = 0 ORDER BY Id DESC;
            """, new { recordId });
        if (m is not null)
        {
            values["handover.minutesNo"] = m.MinutesNo;
            values["handover.handoverDate"] = DateOnly.FromDateTime(m.HandoverDate);
            values["handover.areaM2"] = m.HandoverAreaM2;
            values["handover.electricMeter"] = m.ElectricMeterReading;
            values["handover.waterMeter"] = m.WaterMeterReading;
            values["handover.keysCount"] = m.KeysCount is { } k ? (int)k : null;
            values["handover.accessCardsCount"] = m.AccessCardsCount is { } c ? (int)c : null;
        }
        return new DocumentMergeRecord(documentType, recordId, i.LegalEntityId, i.ProjectId, i.TransactionId, "hdo.HandoverItem",
            $"{i.PlanNo}#{i.Id}", values, new Dictionary<string, IReadOnlyList<MergeValues>>());
    }

    private sealed class ItemRow
    {
        public long Id { get; init; }
        public long LegalEntityId { get; init; }
        public long ProjectId { get; init; }
        public long TransactionId { get; init; }
        public short AttemptNo { get; init; }
        public DateTime? PlannedDate { get; init; }
        public DateTime? AppointmentAt { get; init; }
        public string? AppointmentLocation { get; init; }
        public string PlanNo { get; init; } = "";
        public string PlanName { get; init; } = "";
    }

    private sealed class MinutesRow
    {
        public string MinutesNo { get; init; } = "";
        public DateTime HandoverDate { get; init; }
        public decimal? HandoverAreaM2 { get; init; }
        public decimal? ElectricMeterReading { get; init; }
        public decimal? WaterMeterReading { get; init; }
        public short? KeysCount { get; init; }
        public short? AccessCardsCount { get; init; }
    }
}
