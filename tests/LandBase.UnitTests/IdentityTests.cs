using LandBase.Platform.Identity;
using LandBase.SharedKernel;

namespace LandBase.UnitTests;

public sealed class IdentityTests
{
    private static AuthOptions Options(string? key = null) => new() { SigningKey = key ?? Convert.ToBase64String(new byte[32].Select((_, i) => (byte)(i + 1)).ToArray()) };

    [Theory]
    [InlineData("")]
    [InlineData("not-base64!!")]
    [InlineData("AAAA")] // 3 bytes
    public void Signing_key_is_required_and_strong(string key) =>
        Assert.Throws<InvalidOperationException>(() => new AuthOptions { SigningKey = key }.Validate());

    [Fact]
    public void Passwords_are_hashed_and_verified()
    {
        var p = new PasswordService(Options());
        var hash = p.Hash("Correct-horse-42");
        Assert.DoesNotContain("Correct", hash);
        Assert.True(p.Verify(hash, "Correct-horse-42").Ok);
        Assert.False(p.Verify(hash, "correct-horse-42").Ok);
        Assert.False(p.Verify(null, "anything").Ok);
    }

    [Theory]
    [InlineData("short1A", "user")]
    [InlineData("onlyletterslong", "user")]
    [InlineData("1234567890123", "user")]
    [InlineData("xx-admin-2027-yy", "admin")]
    public void Weak_passwords_are_refused(string password, string user) =>
        Assert.Throws<ValidationException>(() => new PasswordService(Options()).EnsurePolicy(password, user));

    [Fact]
    public async Task Access_tokens_round_trip_and_reject_tampering()
    {
        var now = DateTime.UtcNow;
        var svc = new TokenService(Options());
        var stamp = Guid.NewGuid();
        var (token, expires) = svc.CreateAccessToken(7, 42, 99, stamp, now);
        Assert.Equal(now.AddMinutes(15), expires);
        var ok = await svc.ValidateAsync(token);
        Assert.True(ok.IsValid);
        Assert.Equal("42", ok.Claims[LandBaseClaims.UserId]);
        Assert.Equal(stamp.ToString("N"), ok.Claims[LandBaseClaims.SecurityStamp]);

        var other = new TokenService(Options(Convert.ToBase64String(new byte[32].Select(_ => (byte)9).ToArray())));
        Assert.False((await other.ValidateAsync(token)).IsValid);                          // wrong key
        Assert.False((await svc.ValidateAsync(token[..^2] + "AA")).IsValid);               // tampered signature
        var (old, _) = svc.CreateAccessToken(7, 42, 99, stamp, now.AddHours(-1));
        Assert.False((await svc.ValidateAsync(old)).IsValid);                              // expired
    }

    [Fact]
    public void Refresh_tokens_are_random_and_only_their_hash_is_kept()
    {
        var a = TokenService.NewRefreshToken();
        Assert.NotEqual(a, TokenService.NewRefreshToken());
        Assert.Equal(32, TokenService.HashRefreshToken(a).Length);
        Assert.Equal(TokenService.HashRefreshToken(a), TokenService.HashRefreshToken(a));
    }
}
