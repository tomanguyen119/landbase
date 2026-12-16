using System.Security.Cryptography;
using LandBase.Modules.Crm;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;

namespace LandBase.UnitTests;

public sealed class PiiTests
{
    private static PiiOptions Options(params (string Id, byte[] Key)[] keys) => new()
    {
        Keys = keys.ToDictionary(k => k.Id, k => Convert.ToBase64String(k.Key)),
        ActiveKeyId = keys[^1].Id,
        HashKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
    };

    [Theory]
    [InlineData("0912 345 678", "+84912345678")]
    [InlineData("+84 912.345.678", "+84912345678")]
    [InlineData("84912345678", "+84912345678")]
    [InlineData("(028) 3822-1234", "+842838221234")]
    [InlineData("+1 415 555 0100", "+14155550100")]
    [InlineData("912345678", null)]
    [InlineData("0012345678", null)]
    [InlineData("09123abc78", null)]
    [InlineData("+0912345678", null)]
    public void Phones_become_e164(string raw, string? expected) => Assert.Equal(expected, Pii.NormalizePhone(raw));

    [Fact]
    public void Values_are_masked_as_specified()
    {
        Assert.Equal("09******78", Pii.MaskPhone("+84912345678"));
        Assert.Equal("+14*******00", Pii.MaskPhone("+14155550100"));
        Assert.Equal("n***@g***.com", Pii.MaskEmail("nguyen.van.a@gmail.com"));
        Assert.Equal("0791******34", Pii.MaskIdNumber("079123456734"));
        Assert.Equal("**/**/1985", Pii.MaskDateOfBirth(new DateOnly(1985, 3, 4)));
        Assert.Equal("***, TP. Hồ Chí Minh", Pii.MaskAddress("12 Lê Lợi, Phường Bến Nghé, TP. Hồ Chí Minh"));
        Assert.Equal("nguyen thi dao", Pii.NormalizeName("  Nguyễn   Thị Đào "));
        Assert.Equal("079123456734", Pii.NormalizeIdNumber(" 079 123-456 734 "));
        Assert.Null(Pii.NormalizeIdNumber("12"));
        Assert.Equal("a.b@x.vn", Pii.NormalizeEmail(" A.B@X.VN "));
        Assert.Null(Pii.NormalizeEmail("not-an-email"));
    }

    [Fact]
    public void Encryption_round_trips_binds_the_purpose_and_survives_key_rotation()
    {
        var k1 = RandomNumberGenerator.GetBytes(32);
        var k2 = RandomNumberGenerator.GetBytes(32);
        var oldRing = new PiiProtector(Options(("k1", k1)));
        var enc = oldRing.Encrypt("079123456734", "crm.id");
        Assert.Equal("079123456734", oldRing.Decrypt(enc, "crm.id"));
        Assert.NotEqual(oldRing.Encrypt("079123456734", "crm.id"), enc);               // random nonce
        Assert.ThrowsAny<CryptographicException>(() => oldRing.Decrypt(enc, "crm.phone"));   // purpose is authenticated

        var o = Options(("k1", k1), ("k2", k2));
        var rotated = new PiiProtector(o);
        Assert.Equal("079123456734", rotated.Decrypt(enc, "crm.id"));                   // old values still readable
        Assert.Equal("k2", System.Text.Encoding.ASCII.GetString(rotated.Encrypt("x", "p"), 2, 2));
        var tampered = (byte[])enc.Clone();
        tampered[^1] ^= 1;
        Assert.ThrowsAny<CryptographicException>(() => rotated.Decrypt(tampered, "crm.id"));
        Assert.ThrowsAny<CryptographicException>(() => new PiiProtector(Options(("k9", k2))).Decrypt(enc, "crm.id"));
    }

    [Fact]
    public void Hashes_are_keyed_per_tenant_and_purpose()
    {
        var p = new PiiProtector(Options(("k1", RandomNumberGenerator.GetBytes(32))));
        Assert.Equal(p.Hash(1, "crm.phone", "+84912345678"), p.Hash(1, "crm.phone", "+84912345678"));
        Assert.NotEqual(p.Hash(1, "crm.phone", "+84912345678"), p.Hash(2, "crm.phone", "+84912345678"));
        Assert.NotEqual(p.Hash(1, "crm.phone", "+84912345678"), p.Hash(1, "crm.email", "+84912345678"));
        Assert.Equal(32, p.Hash(1, "a", "b").Length);
    }

    [Fact]
    public void Missing_or_weak_keys_stop_start_up()
    {
        Assert.Throws<InvalidOperationException>(() => new PiiProtector(new PiiOptions()));
        Assert.Throws<InvalidOperationException>(() => new PiiProtector(new PiiOptions
            { Keys = new() { ["k1"] = Convert.ToBase64String(new byte[16]) }, ActiveKeyId = "k1", HashKey = Convert.ToBase64String(new byte[32]) }));
        Assert.Throws<InvalidOperationException>(() => new PiiProtector(new PiiOptions
            { Keys = new() { ["k1"] = Convert.ToBase64String(new byte[32]) }, ActiveKeyId = "k1", HashKey = "" }));
        Assert.Throws<InvalidOperationException>(() => new PiiProtector(new PiiOptions
            { Keys = new() { ["k1"] = Convert.ToBase64String(new byte[32]) }, ActiveKeyId = "k2", HashKey = Convert.ToBase64String(new byte[32]) }));
    }

    [Fact]
    public void Contact_values_are_normalised_before_hashing_so_formats_match()
    {
        var p = new PiiProtector(Options(("k1", RandomNumberGenerator.GetBytes(32))));
        var a = PiiValues.Contact(p, 7, "PHONE", "0912 345 678", "phone");
        var b = PiiValues.Contact(p, 7, "ZALO", "+84912345678", "zalo");
        Assert.Equal(a.Hash, b.Hash);                    // a Zalo number matches the same phone
        Assert.Equal("09******78", a.Masked);
        Assert.Equal("+84912345678", p.Decrypt(b.Enc, "crm.zalo"));
        Assert.Throws<LandBase.SharedKernel.ValidationException>(() => PiiValues.Contact(p, 7, "EMAIL", "x@", "email"));
    }

    [Fact]
    public void Manual_lead_transitions_follow_the_state_machine()
    {
        Assert.Equal(["LOST"], LeadService.ManualTransitions["NEW"]);
        Assert.DoesNotContain("CONVERTED", LeadService.ManualTransitions.Values.SelectMany(v => v));
        Assert.DoesNotContain("DUPLICATE", LeadService.ManualTransitions.Values.SelectMany(v => v));
        Assert.False(LeadService.ManualTransitions.ContainsKey("CONVERTED"));
    }
}
