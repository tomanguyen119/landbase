using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using LandBase.SharedKernel;

namespace LandBase.Platform.Rules.CustomFields;

/// <summary>Data classification of a custom field (ADR-096): normal personal / business data or sensitive (masked, special permission).</summary>
public static class CustomFieldClassifications
{
    public const string Normal = "THONG_THUONG";
    public const string Sensitive = "NHAY_CAM";
    public static readonly IReadOnlyList<string> All = [Normal, Sensitive];
    public static string Of(bool sensitive) => sensitive ? Sensitive : Normal;
}

public static class CustomFieldTypes
{
    public const string Text = "TEXT";
    public const string LongText = "LONG_TEXT";
    public const string Number = "NUMBER";
    public const string Money = "MONEY";
    public const string Date = "DATE";
    public const string Boolean = "BOOLEAN";
    public const string Select = "SELECT";
    public const string MultiSelect = "MULTI_SELECT";
    public const string User = "USER";

    public static readonly IReadOnlyList<string> All = [Text, LongText, Number, Money, Date, Boolean, Select, MultiSelect, User];
    public static bool HasOptions(string type) => type is Select or MultiSelect;
    public static bool IsNumeric(string type) => type is Number or Money;
    public static bool IsText(string type) => type is Text or LongText;
}

/// <summary>
/// Pure validation of custom field definitions and values (ADR-079). No arbitrary regular expression is accepted from tenants (ReDoS):
/// only the presets below, each linear and evaluated with a timeout.
/// </summary>
public static class CustomFieldRules
{
    public const int TextDefaultMaxLength = 500;
    public const int TextMaxLength = 1000;
    public const int LongTextMaxLength = 4000;
    public const int MaxOptions = 200;
    public const int MaxMultiSelect = 50;
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(100);

    /// <summary>Validation presets: code → (pattern, Vietnamese message). Only TEXT fields use them.</summary>
    public static readonly IReadOnlyDictionary<string, (Regex Pattern, string Message)> Presets = new Dictionary<string, (Regex, string)>(StringComparer.Ordinal)
    {
        ["PHONE_VN"] = (new Regex(@"^(\+84|0)[0-9]{9,10}$", RegexOptions.CultureInvariant, RegexTimeout), "Số điện thoại Việt Nam không hợp lệ (0xxxxxxxxx hoặc +84xxxxxxxxx)."),
        ["EMAIL"] = (new Regex(@"^[^@\s]{1,64}@[^@\s.]{1,63}(\.[^@\s.]{1,63}){1,5}$", RegexOptions.CultureInvariant, RegexTimeout), "Địa chỉ e-mail không hợp lệ."),
        ["URL"] = (new Regex(@"^https?://[^\s]{1,2000}$", RegexOptions.CultureInvariant, RegexTimeout), "Đường dẫn phải bắt đầu bằng http:// hoặc https://."),
        ["DIGITS"] = (new Regex(@"^[0-9]{1,100}$", RegexOptions.CultureInvariant, RegexTimeout), "Chỉ được nhập chữ số."),
        ["CODE"] = (new Regex(@"^[A-Za-z0-9][A-Za-z0-9_.\-/]{0,99}$", RegexOptions.CultureInvariant, RegexTimeout), "Chỉ gồm chữ không dấu, số và _ . - /"),
    };

    private static readonly Regex CodePattern = new("^[A-Z][A-Z0-9_]{0,49}$", RegexOptions.CultureInvariant, RegexTimeout);

    /// <summary>
    /// Personal identifiers and financial account data belong to CRM's encrypted fields (05 §6.3), never to free custom fields. The check runs on
    /// the unaccented code and label; it is a guard rail, not a classifier (ADR-079 asks administrators not to define such fields).
    /// </summary>
    private static readonly string[] ForbiddenTokens =
    [
        "CCCD", "CMND", "CMT", "CANCUOC", "HOCHIEU", "PASSPORT", "SODINHDANH", "MADINHDANH", "NATIONALID", "IDNUMBER", "IDCARD",
        "SOTAIKHOAN", "STK", "TAIKHOANNGANHANG", "BANKACCOUNT", "ACCOUNTNUMBER", "ACCOUNTNO", "IBAN", "SWIFT", "SOTHE", "CARDNUMBER", "CVV",
        "MATKHAU", "PASSWORD", "MASOTHUECANHAN",
        // ADR-096 (BQ-172): personal tax code, social / health insurance, driving licence …
        "MSTCANHAN", "MSTCN", "MSTNGUOIMUA", "THUETNCN", "PERSONALTAXCODE", "PERSONALTAXID",
        "BHXH", "BAOHIEMXAHOI", "SOCIALINSURANCE", "BHYT", "BAOHIEMYTE", "HEALTHINSURANCE",
        "GPLX", "BANGLAI", "GIAYPHEPLAIXE", "DRIVINGLICENSE", "DRIVERLICENSE", "DRIVINGLICENCE",
        // … and the sensitive categories (health, religion, political opinion, criminal record, biometrics, sexual orientation, location)
        "SUCKHOE", "BENHAN", "BENHLY", "TIENSUBENH", "HEALTH", "MEDICAL",
        "TONGIAO", "RELIGION", "CHINHKIEN", "QUANDIEMCHINHTRI", "POLITICAL",
        "TIENAN", "TIENSU", "CRIMINAL",
        "SINHTRAC", "VANTAY", "MONGMAT", "KHUONMAT", "BIOMETRIC", "FINGERPRINT", "FACEID",
        "XUHUONGTINHDUC", "TINHDUC", "SEXUAL",
        "DINHVI", "VITRICANHAN", "VITRIHIENTAI", "TOADOGPS", "GEOLOCATION",
    ];

    public static string Fold(string text)
    {
        var d = text.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(d.Length);
        foreach (var ch in d)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue;
            var c = ch switch { 'đ' => 'd', 'Đ' => 'D', _ => ch };
            if (char.IsLetterOrDigit(c)) sb.Append(char.ToUpperInvariant(c));
        }
        return sb.ToString();
    }

    public static bool LooksLikeRestrictedPii(string code, string label)
    {
        var folded = Fold(code) + "|" + Fold(label);
        return ForbiddenTokens.Any(t => folded.Contains(t, StringComparison.Ordinal));
    }

    public static string NormalizeCode(string? code, string field)
    {
        var c = (code ?? "").Trim().ToUpperInvariant();
        if (!CodePattern.IsMatch(c))
            throw ValidationException.For(field, "Mã chỉ gồm chữ in hoa không dấu, số và dấu gạch dưới, bắt đầu bằng chữ (tối đa 50 ký tự).");
        return c;
    }

    /// <summary>Definition-level validation of the type-specific settings. Returns the normalised settings.</summary>
    public static (short? Decimals, decimal? Min, decimal? Max, int? MaxLength, string? Preset) ValidateSettings(string type, short? decimals,
        decimal? min, decimal? max, int? maxLength, string? preset)
    {
        preset = string.IsNullOrWhiteSpace(preset) ? null : preset.Trim().ToUpperInvariant();
        if (preset is not null && (type != CustomFieldTypes.Text || !Presets.ContainsKey(preset)))
            throw ValidationException.For("validationPreset", "Mẫu kiểm tra không hợp lệ (chỉ dùng cho trường văn bản, theo danh sách có sẵn).");
        if (CustomFieldTypes.IsNumeric(type))
        {
            var maxDecimals = type == CustomFieldTypes.Money ? 4 : 6;
            var d = decimals ?? 0;
            if (d < 0 || d > maxDecimals) throw ValidationException.For("decimals", $"Số chữ số thập phân từ 0 đến {maxDecimals}.");
            if (min is { } a && max is { } b && b < a) throw ValidationException.For("maxValue", "Giá trị lớn nhất phải ≥ giá trị nhỏ nhất.");
            return (d, min, max, null, null);
        }
        if (decimals is not null && decimals != 0) throw ValidationException.For("decimals", "Chỉ trường số / tiền có số chữ số thập phân.");
        if (min is not null || max is not null) throw ValidationException.For("minValue", "Chỉ trường số / tiền có giới hạn nhỏ nhất / lớn nhất.");
        if (CustomFieldTypes.IsText(type))
        {
            var cap = type == CustomFieldTypes.Text ? TextMaxLength : LongTextMaxLength;
            var len = maxLength ?? (type == CustomFieldTypes.Text ? TextDefaultMaxLength : LongTextMaxLength);
            if (len < 1 || len > cap) throw ValidationException.For("maxLength", $"Độ dài tối đa từ 1 đến {cap} ký tự.");
            return (null, null, null, len, preset);
        }
        if (maxLength is not null) throw ValidationException.For("maxLength", "Chỉ trường văn bản có độ dài tối đa.");
        return (null, null, null, null, null);
    }

    /// <summary>The column representation of one value (null = cleared).</summary>
    public sealed record StoredValue(string? Text, decimal? Number, DateOnly? Date, bool? Bool, long? UserId)
    {
        public static readonly StoredValue Empty = new(null, null, null, null, null);
        public bool IsEmpty => Text is null && Number is null && Date is null && Bool is null && UserId is null;
    }

    /// <summary>What a value is checked against.</summary>
    public sealed record FieldSpec(string Code, string Label, string DataType, short? Decimals, decimal? MinValue, decimal? MaxValue, int? MaxLength,
        string? ValidationPreset, IReadOnlyDictionary<string, bool> Options);

    /// <summary>
    /// Parses and validates a JSON value for the field. Option codes must exist; an inactive option is accepted only when it is already held
    /// (<paramref name="current"/>), so deactivating an option never invalidates existing records. USER existence is checked by the caller.
    /// Error messages are keyed by the field code.
    /// </summary>
    public static StoredValue Parse(FieldSpec f, JsonElement? json, StoredValue? current = null)
    {
        if (json is not { } v || v.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) return StoredValue.Empty;
        ValidationException Bad(string message) => ValidationException.For(f.Code, $"{f.Label}: {message}");
        switch (f.DataType)
        {
            case CustomFieldTypes.Text or CustomFieldTypes.LongText:
            {
                if (v.ValueKind != JsonValueKind.String) throw Bad("phải là văn bản.");
                var s = v.GetString()!.Trim();
                if (s.Length == 0) return StoredValue.Empty;
                if (f.DataType == CustomFieldTypes.Text && (s.Contains('\n') || s.Contains('\r'))) throw Bad("chỉ một dòng.");
                if (s.Length > (f.MaxLength ?? TextDefaultMaxLength)) throw Bad($"tối đa {f.MaxLength} ký tự.");
                if (f.ValidationPreset is { } p && Presets.TryGetValue(p, out var preset))
                {
                    bool ok;
                    try { ok = preset.Pattern.IsMatch(s); }
                    catch (RegexMatchTimeoutException) { ok = false; }
                    if (!ok) throw Bad(preset.Message);
                }
                return StoredValue.Empty with { Text = s };
            }
            case CustomFieldTypes.Number or CustomFieldTypes.Money:
            {
                decimal d;
                if (v.ValueKind == JsonValueKind.Number) d = v.GetDecimal();
                else if (v.ValueKind == JsonValueKind.String && v.GetString()!.Trim() is { Length: > 0 } t)
                {
                    if (!decimal.TryParse(t, NumberStyles.Number, CultureInfo.InvariantCulture, out d)) throw Bad("phải là số.");
                }
                else if (v.ValueKind == JsonValueKind.String) return StoredValue.Empty;
                else throw Bad("phải là số.");
                if (decimal.Round(d, f.Decimals ?? 0) != d) throw Bad($"tối đa {f.Decimals ?? 0} chữ số thập phân.");
                if (Math.Abs(d) >= 10_000_000_000_000m) throw Bad("giá trị quá lớn.");
                if (f.MinValue is { } min && d < min) throw Bad($"không nhỏ hơn {min.ToString(CultureInfo.InvariantCulture)}.");
                if (f.MaxValue is { } max && d > max) throw Bad($"không lớn hơn {max.ToString(CultureInfo.InvariantCulture)}.");
                return StoredValue.Empty with { Number = d };
            }
            case CustomFieldTypes.Date:
            {
                if (v.ValueKind != JsonValueKind.String) throw Bad("phải là ngày (yyyy-MM-dd).");
                var s = v.GetString()!.Trim();
                if (s.Length == 0) return StoredValue.Empty;
                if (!DateOnly.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) || date.Year < 1900 || date.Year > 2200)
                    throw Bad("phải là ngày hợp lệ (yyyy-MM-dd).");
                return StoredValue.Empty with { Date = date };
            }
            case CustomFieldTypes.Boolean:
                return v.ValueKind switch
                {
                    JsonValueKind.True => StoredValue.Empty with { Bool = true },
                    JsonValueKind.False => StoredValue.Empty with { Bool = false },
                    _ => throw Bad("phải là có / không."),
                };
            case CustomFieldTypes.Select:
            {
                if (v.ValueKind != JsonValueKind.String) throw Bad("phải là mã lựa chọn.");
                var code = v.GetString()!.Trim().ToUpperInvariant();
                if (code.Length == 0) return StoredValue.Empty;
                CheckOption(f, code, current?.Text == code, Bad);
                return StoredValue.Empty with { Text = code };
            }
            case CustomFieldTypes.MultiSelect:
            {
                if (v.ValueKind != JsonValueKind.Array) throw Bad("phải là danh sách mã lựa chọn.");
                var held = current?.Text is { } cur ? ReadCodes(cur) : [];
                var codes = new SortedSet<string>(StringComparer.Ordinal);
                foreach (var item in v.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.String) throw Bad("phải là danh sách mã lựa chọn.");
                    var code = item.GetString()!.Trim().ToUpperInvariant();
                    if (code.Length == 0) continue;
                    CheckOption(f, code, held.Contains(code), Bad);
                    codes.Add(code);
                }
                if (codes.Count > MaxMultiSelect) throw Bad($"chọn tối đa {MaxMultiSelect} mục.");
                return codes.Count == 0 ? StoredValue.Empty : StoredValue.Empty with { Text = JsonSerializer.Serialize(codes) };
            }
            case CustomFieldTypes.User:
            {
                long id;
                if (v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out id)) { }
                else if (v.ValueKind == JsonValueKind.String && long.TryParse(v.GetString(), out id)) { }
                else throw Bad("phải là người dùng.");
                if (id <= 0) throw Bad("phải là người dùng.");
                return StoredValue.Empty with { UserId = id };
            }
            default:
                throw Bad("kiểu dữ liệu không hỗ trợ.");
        }
    }

    private static void CheckOption(FieldSpec f, string code, bool alreadyHeld, Func<string, ValidationException> bad)
    {
        if (!f.Options.TryGetValue(code, out var active)) throw bad($"lựa chọn '{code}' không tồn tại.");
        if (!active && !alreadyHeld) throw bad($"lựa chọn '{code}' đã ngừng dùng.");
    }

    public static IReadOnlyList<string> ReadCodes(string json)
    {
        try { return JsonSerializer.Deserialize<List<string>>(json) ?? []; }
        catch (JsonException) { return []; }
    }

    /// <summary>The API representation of a stored value (string, number, bool, "yyyy-MM-dd", string[] or user id).</summary>
    public static object? ToApi(string type, StoredValue v) => type switch
    {
        CustomFieldTypes.Number or CustomFieldTypes.Money => v.Number,
        CustomFieldTypes.Date => v.Date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        CustomFieldTypes.Boolean => v.Bool,
        CustomFieldTypes.MultiSelect => v.Text is null ? null : ReadCodes(v.Text),
        CustomFieldTypes.User => v.UserId,
        _ => v.Text,
    };

    /// <summary>Comparable form for audit and change detection.</summary>
    public static string? Display(string type, StoredValue v) => ToApi(type, v) switch
    {
        null => null,
        IReadOnlyList<string> list => string.Join(",", list),
        decimal d => d.ToString(CultureInfo.InvariantCulture),
        bool b => b ? "true" : "false",
        var o => Convert.ToString(o, CultureInfo.InvariantCulture),
    };
}
