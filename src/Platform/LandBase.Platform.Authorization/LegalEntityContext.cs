using LandBase.SharedKernel;

namespace LandBase.Platform.Authorization;

public sealed record UserLegalEntity(long LegalEntityId, bool IsDefault);

/// <summary>
/// LE_ctx (05 §2, 06 §1.5): the legal entities a request works in, from the X-Legal-Entity-Id header and the user's memberships.
/// </summary>
public static class LegalEntityContext
{
    public const string HeaderName = "X-Legal-Entity-Id";

    public static IReadOnlyList<long> Resolve(string? header, bool isReadOnlyRequest, IReadOnlyList<UserLegalEntity> memberships, Func<bool> canGroupView)
    {
        var mine = memberships.Select(m => m.LegalEntityId).ToHashSet();
        if (string.IsNullOrWhiteSpace(header))
        {
            var def = memberships.FirstOrDefault(m => m.IsDefault) ?? (memberships.Count == 1 ? memberships[0] : null);
            if (def is not null) return [def.LegalEntityId];
            if (memberships.Count > 1 && !isReadOnlyRequest)
                throw new LegalEntityRequiredException();
            return [];
        }
        var value = header.Trim();
        if (string.Equals(value, "ALL", StringComparison.OrdinalIgnoreCase))
        {
            if (!isReadOnlyRequest) throw new LegalEntityRequiredException();
            if (!canGroupView()) throw new AccessDeniedException("LEGAL_ENTITY_FORBIDDEN", "Bạn không có quyền xem gộp nhiều pháp nhân.");
            return [.. mine.Order()];
        }
        if (!long.TryParse(value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var id) || id < 1)
            throw ValidationException.For(HeaderName, "X-Legal-Entity-Id phải là id pháp nhân hoặc ALL.");
        if (!mine.Contains(id)) throw new AccessDeniedException("LEGAL_ENTITY_FORBIDDEN", "Bạn không thuộc pháp nhân này.");
        return [id];
    }
}

public sealed class LegalEntityRequiredException()
    : AppException("LEGAL_ENTITY_REQUIRED", "Lệnh ghi phải chỉ định một pháp nhân cụ thể (không dùng ALL).", 400);
