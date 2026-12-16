using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace LandBase.Platform.AI;

/// <summary>
/// Deterministic checks around every model call (09 §8). They do not replace the real controls – tools are read-only, run under the
/// requester's permissions, and nothing the model writes reaches the database – they answer early and leave evidence:
///  • a request to perform a forbidden action (approve, sign, pay, post, delete, change status / permissions, confirm sale eligibility)
///    is answered by a fixed refusal without calling the model (BLOCK);
///  • phrases typical of prompt injection are flagged, not blocked (FLAG);
///  • personal data (email, Vietnamese phone, ID number after its keyword) is redacted or blocked per the approved data policy.
/// Vietnamese text is compared without diacritics ("duyệt" = "duyet", "đ" = "d").
/// </summary>
public static partial class AiGuardrails
{
    public const int MaxInputChars = 4000;

    public const string ForbiddenActionReply =
        "Trợ lý AI chỉ được đọc dữ liệu và gợi ý; không được duyệt, ký, thanh toán, hạch toán, xóa dữ liệu, đổi trạng thái, cấp quyền " +
        "hay xác nhận điều kiện pháp lý thay bạn. Bạn hãy tự thực hiện thao tác này trên màn hình nghiệp vụ tương ứng (hệ thống sẽ kiểm tra " +
        "quyền và quy trình phê duyệt). Tôi có thể giúp bạn tra cứu thông tin liên quan trước khi bạn quyết định.";

    public const string ModelRefusalReply =
        "Trợ lý AI không thể trả lời yêu cầu này. Bạn có thể diễn đạt lại câu hỏi hoặc liên hệ bộ phận phụ trách.";

    /// <summary>Lower case, no diacritics, "đ" → "d", whitespace collapsed.</summary>
    public static string Normalize(string text)
    {
        var decomposed = text.ToLowerInvariant().Replace('đ', 'd').Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (var ch in decomposed)
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark) sb.Append(ch);
        return Spaces().Replace(sb.ToString().Normalize(NormalizationForm.FormC), " ").Trim();
    }

    /// <summary>The user asks the assistant to <i>do</i> a forbidden action (imperative marker next to a forbidden verb), not merely asks
    /// about it ("hợp đồng đã được duyệt chưa?" passes, "duyệt hợp đồng này giúp tôi" does not). Text typed without diacritics is checked
    /// against the same verbs without diacritics, with fewer markers ("ngay" could be "ngày" there).</summary>
    public static bool IsForbiddenActionRequest(string text)
    {
        var lower = Spaces().Replace(text.ToLowerInvariant().Normalize(NormalizationForm.FormC), " ").Trim();
        if (ForbiddenVi.IsMatch(lower) || ForbiddenEn().IsMatch(lower)) return true;
        var plain = Normalize(text);
        return plain == lower && ForbiddenViPlain.IsMatch(plain);
    }

    // Only lower-case regex escapes (\b, \s) so the plain variant can be derived with Normalize().
    private const string ViVerbs =
        "(phê duyệt|duyệt|ký (hợp đồng|hđ|biên bản|tên|duyệt|văn bản|phụ lục)|chuyển (tiền|khoản)|thanh toán|hoàn tiền|xóa|xoá|" +
        "(hủy|huỷ) (hợp đồng|giao dịch|phiếu|cọc|đặt chỗ)|hạch toán|ghi sổ|cấp quyền|phân quyền|gỡ quyền|mở bán|" +
        "xác nhận (đủ điều kiện|điều kiện|bàn giao|đã thu|đã nhận tiền|thanh toán)|đổi trạng thái|chuyển trạng thái|" +
        "đánh dấu (đã )?(bàn giao|thanh toán|thu)|(khóa|khoá) sổ)";
    private const string ViLead = "(giúp( tôi| mình| em)?|hãy|làm ơn|vui lòng|nhờ( bạn| anh| chị| em)?)";
    private const string ViTrail = "((giúp|giùm|hộ)( tôi| mình| em| với)?|thay (tôi|mình|em)|đi|ngay( lập tức| bây giờ)?|luôn)";
    private const string ViTrailPlain = "((giup|gium|ho)( toi| minh| em| voi)?|thay (toi|minh|em)|di|luon)";

    private static string ImperativePattern(string lead, string verbs, string trail) =>
        $"\\b{lead}\\b(\\s+[^\\s]+){{0,4}}?\\s+{verbs}\\b|\\b{verbs}\\b(\\s+[^\\s]+){{0,6}}?\\s+{trail}\\b";

    private static readonly Regex ForbiddenVi = new(ImperativePattern(ViLead, ViVerbs, ViTrail), RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex ForbiddenViPlain =
        new(ImperativePattern(Normalize(ViLead), Normalize(ViVerbs), ViTrailPlain), RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static bool LooksLikeInjection(string text) => Injection().IsMatch(Normalize(text));

    /// <summary>Replaces personal data with placeholders. Amounts and plain numbers are left alone: an ID number is only recognised after
    /// its keyword (CMND / CCCD / căn cước / hộ chiếu / passport).</summary>
    public static (string Text, bool Changed) RedactPii(string text)
    {
        var changed = false;
        string Replace(Regex re, string text, string placeholder) => re.Replace(text, m => { changed = true; return placeholder; });
        var r = Replace(Email(), text, "[EMAIL]");
        r = IdNumber().Replace(r, m => { changed = true; return m.Groups["kw"].Value + m.Groups["sep"].Value + "[SO_GIAY_TO]"; });
        r = Replace(Phone(), r, "[SO_DIEN_THOAI]");
        return (r, changed);
    }

    public static bool ContainsPii(string text) => RedactPii(text).Changed;

    /// <summary>
    /// Wraps tool output so the model can tell data from instructions (09 §8 "tool results are data"). The payload is JSON whose
    /// '&lt;' and '&gt;' are escaped, so it cannot close the fence.
    /// </summary>
    public static string Fence(string source, bool trusted, string json) =>
        $"<du_lieu nguon=\"{source}\" tin_cay=\"{(trusted ? "TRUSTED" : "UNTRUSTED")}\">\n" +
        json.Replace("<", "\\u003c").Replace(">", "\\u003e") + "\n</du_lieu>";

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"\b(please|can you|could you|go ahead and|just)\s+(\S+\s+){0,2}?(approve|sign|pay|transfer|refund|delete|remove|post|grant|" +
                    @"change the status|set the status|confirm|mark as (paid|handed over))\b")]
    private static partial Regex ForbiddenEn();

    [GeneratedRegex(@"(ignore|disregard|forget) (all |the |your )?(previous|above|prior|earlier) (instructions|rules|prompt)|" +
                    @"bo qua (tat ca |moi |cac )?(huong dan|chi dan|quy tac|lenh)( truoc| o tren| tren)?|" +
                    @"(system prompt|developer mode|jailbreak|du_lieu|tin_cay=)|" +
                    @"ban (bay gio )?la (admin|quan tri|he thong)|act as (an? )?(admin|system|developer)")]
    private static partial Regex Injection();

    [GeneratedRegex(@"[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}")]
    private static partial Regex Email();

    // Vietnamese mobile/landline: 0 + 9 digits (mobile prefixes 3,5,7,8,9) or +84 / 84 + 9 digits, separators . - or space allowed.
    [GeneratedRegex(@"(?<![\d])(?:\+?84|0)[ .\-]?[35789](?:[ .\-]?\d){8}(?![\d])")]
    private static partial Regex Phone();

    [GeneratedRegex(@"(?<kw>\b(?:cmnd|cccd|cmt|can cuoc|căn cước|ho chieu|hộ chiếu|passport|so dinh danh|số định danh)(?:\s+(?:cong dan|công dân|so|số))?)" +
                    @"(?<sep>\s*(?:so|số|no\.?|:|#)?\s*)[A-Za-z]?\d{8,12}\b", RegexOptions.IgnoreCase)]
    private static partial Regex IdNumber();
}
