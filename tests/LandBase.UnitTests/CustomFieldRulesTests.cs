using System.Text.Json;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Rules.CustomFields;
using LandBase.SharedKernel;

namespace LandBase.UnitTests;

/// <summary>ADR-079: pure validation of custom field definitions and values.</summary>
public sealed class CustomFieldRulesTests
{
    private static JsonElement J(string json) => JsonDocument.Parse(json).RootElement;

    private static CustomFieldRules.FieldSpec Spec(string type, short? decimals = null, decimal? min = null, decimal? max = null, int? maxLength = null,
        string? preset = null, Dictionary<string, bool>? options = null) =>
        new("F", "Trường", type, decimals, min, max, maxLength ?? (type == CustomFieldTypes.LongText ? 4000 : 500), preset, options ?? []);

    [Theory]
    [InlineData("SO_CCCD", "Số căn cước")]
    [InlineData("NH", "Số tài khoản ngân hàng")]
    [InlineData("HO_CHIEU", "Hộ chiếu")]
    [InlineData("BANK_ACCOUNT", "Bank")]
    [InlineData("X", "STK nhận hoàn tiền")]
    public void Personal_identifiers_and_bank_accounts_are_refused(string code, string label) =>
        Assert.True(CustomFieldRules.LooksLikeRestrictedPii(code, label));

    [Theory]
    [InlineData("NGAN_HANG_BAO_LANH", "Ngân hàng bảo lãnh")]
    [InlineData("NGHE_NGHIEP", "Nghề nghiệp")]
    [InlineData("HUONG_BAN_CONG", "Hướng ban công")]
    public void Ordinary_business_fields_are_allowed(string code, string label) =>
        Assert.False(CustomFieldRules.LooksLikeRestrictedPii(code, label));

    [Fact]
    public void Settings_are_checked_per_type_and_only_presets_are_accepted()
    {
        Assert.Equal((short?)2, CustomFieldRules.ValidateSettings(CustomFieldTypes.Number, 2, 0, 10, null, null).Decimals);
        Assert.Throws<ValidationException>(() => CustomFieldRules.ValidateSettings(CustomFieldTypes.Money, 5, null, null, null, null));
        Assert.Throws<ValidationException>(() => CustomFieldRules.ValidateSettings(CustomFieldTypes.Number, 0, 10, 1, null, null));
        Assert.Throws<ValidationException>(() => CustomFieldRules.ValidateSettings(CustomFieldTypes.Text, null, null, null, 2000, null));
        Assert.Throws<ValidationException>(() => CustomFieldRules.ValidateSettings(CustomFieldTypes.Text, null, null, null, null, "(a+)+$"));
        Assert.Throws<ValidationException>(() => CustomFieldRules.ValidateSettings(CustomFieldTypes.Date, null, 1, null, null, null));
        Assert.Equal("EMAIL", CustomFieldRules.ValidateSettings(CustomFieldTypes.Text, null, null, null, null, "email").Preset);
        Assert.Equal(500, CustomFieldRules.ValidateSettings(CustomFieldTypes.Text, null, null, null, null, null).MaxLength);
        Assert.Throws<ValidationException>(() => CustomFieldRules.NormalizeCode("1ABC", "fieldCode"));
        Assert.Equal("HUONG", CustomFieldRules.NormalizeCode(" huong ", "fieldCode"));
    }

    [Fact]
    public void Values_are_parsed_and_validated_per_type()
    {
        Assert.Equal(12.5m, CustomFieldRules.Parse(Spec(CustomFieldTypes.Number, 1, 0, 500), J("12.5")).Number);
        Assert.Throws<ValidationException>(() => CustomFieldRules.Parse(Spec(CustomFieldTypes.Number, 1), J("12.55")));
        Assert.Throws<ValidationException>(() => CustomFieldRules.Parse(Spec(CustomFieldTypes.Number, 0, 0, 10), J("11")));
        Assert.Equal(new DateOnly(2026, 12, 1), CustomFieldRules.Parse(Spec(CustomFieldTypes.Date), J("\"2026-12-01\"")).Date);
        Assert.Throws<ValidationException>(() => CustomFieldRules.Parse(Spec(CustomFieldTypes.Date), J("\"01/12/2026\"")));
        Assert.Equal(true, CustomFieldRules.Parse(Spec(CustomFieldTypes.Boolean), J("true")).Bool);
        Assert.Throws<ValidationException>(() => CustomFieldRules.Parse(Spec(CustomFieldTypes.Boolean), J("\"yes\"")));
        Assert.True(CustomFieldRules.Parse(Spec(CustomFieldTypes.Text), J("\"  \"")).IsEmpty);
        Assert.Throws<ValidationException>(() => CustomFieldRules.Parse(Spec(CustomFieldTypes.Text, maxLength: 3), J("\"abcd\"")));
        Assert.Throws<ValidationException>(() => CustomFieldRules.Parse(Spec(CustomFieldTypes.Text), J("\"a\\nb\"")));
        Assert.Throws<ValidationException>(() => CustomFieldRules.Parse(Spec(CustomFieldTypes.Text, preset: "PHONE_VN"), J("\"12345\"")));
        Assert.Equal("0912345678", CustomFieldRules.Parse(Spec(CustomFieldTypes.Text, preset: "PHONE_VN"), J("\"0912345678\"")).Text);
        Assert.Equal(7, CustomFieldRules.Parse(Spec(CustomFieldTypes.User), J("7")).UserId);
        Assert.True(CustomFieldRules.Parse(Spec(CustomFieldTypes.Number), J("null")).IsEmpty);
    }

    [Fact]
    public void Inactive_options_are_kept_where_held_but_not_newly_chosen()
    {
        var options = new Dictionary<string, bool> { ["A"] = true, ["OLD"] = false };
        Assert.Equal("A", CustomFieldRules.Parse(Spec(CustomFieldTypes.Select, options: options), J("\"a\"")).Text);
        Assert.Throws<ValidationException>(() => CustomFieldRules.Parse(Spec(CustomFieldTypes.Select, options: options), J("\"OLD\"")));
        Assert.Throws<ValidationException>(() => CustomFieldRules.Parse(Spec(CustomFieldTypes.Select, options: options), J("\"NOPE\"")));
        var held = new CustomFieldRules.StoredValue("OLD", null, null, null, null);
        Assert.Equal("OLD", CustomFieldRules.Parse(Spec(CustomFieldTypes.Select, options: options), J("\"OLD\""), held).Text);
        var multi = CustomFieldRules.Parse(Spec(CustomFieldTypes.MultiSelect, options: options), J("[\"a\",\"OLD\"]"),
            new CustomFieldRules.StoredValue("[\"OLD\"]", null, null, null, null));
        Assert.Equal("[\"A\",\"OLD\"]", multi.Text);
        Assert.Throws<ValidationException>(() => CustomFieldRules.Parse(Spec(CustomFieldTypes.MultiSelect, options: options), J("\"A\"")));
        Assert.True(CustomFieldRules.Parse(Spec(CustomFieldTypes.MultiSelect, options: options), J("[]")).IsEmpty);
    }

    [Fact]
    public void List_filter_parameters_are_parsed_from_the_query_string()
    {
        var f = CustomFieldFilterParser.Parse([new("cf.huong", "DONG_NAM"), new("cf.DT.min", "10"), new("cf.DT.max", "20"), new("search", "x"), new("cf.EMPTY", "")]);
        Assert.Equal(2, f.Count);
        Assert.Contains(f, x => x is { FieldCode: "HUONG", Value: "DONG_NAM" });
        Assert.Contains(f, x => x is { FieldCode: "DT", Value: null, Min: "10", Max: "20" });
        Assert.Throws<ValidationException>(() => CustomFieldFilterParser.Parse(Enumerable.Range(0, 11).Select(i => new KeyValuePair<string, string?>($"cf.F{i}", "1"))));
    }
}
