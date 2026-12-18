namespace LandBase.Platform.Identity;

/// <summary>
/// Authentication settings. The signing key comes from the environment / secret store (Auth__SigningKey, base64, ≥ 32 bytes) and is
/// never committed; start-up fails without it. The numeric values are technical security defaults, configurable per deployment.
/// </summary>
public sealed class AuthOptions
{
    public const string Section = "Auth";

    public string Issuer { get; set; } = "landbase";
    public string Audience { get; set; } = "landbase-api";
    public string SigningKey { get; set; } = "";
    public int AccessTokenMinutes { get; set; } = 15;
    public int RefreshTokenDays { get; set; } = 7;
    public int MaxFailedLogins { get; set; } = 5;
    public int LockoutMinutes { get; set; } = 15;
    public int StepUpMinutes { get; set; } = 5;
    public int MinPasswordLength { get; set; } = 12;
    /// <summary>Lifetime of a self-service password reset link (minutes).</summary>
    public int PasswordResetMinutes { get; set; } = 30;
    /// <summary>Base URL of the web app for the reset link (e.g. https://erp.example.vn). Empty: self-service reset is off.</summary>
    public string PublicWebUrl { get; set; } = "";

    public byte[] SigningKeyBytes()
    {
        if (string.IsNullOrWhiteSpace(SigningKey))
            throw new InvalidOperationException("Auth:SigningKey is not configured (base64, at least 32 bytes, from a secret store).");
        byte[] key;
        try { key = Convert.FromBase64String(SigningKey); }
        catch (FormatException) { throw new InvalidOperationException("Auth:SigningKey must be base64."); }
        if (key.Length < 32) throw new InvalidOperationException("Auth:SigningKey must be at least 32 bytes.");
        return key;
    }

    public void Validate()
    {
        _ = SigningKeyBytes();
        if (AccessTokenMinutes is < 1 or > 60) throw new InvalidOperationException("Auth:AccessTokenMinutes must be 1..60.");
        if (RefreshTokenDays is < 1 or > 30) throw new InvalidOperationException("Auth:RefreshTokenDays must be 1..30.");
        if (MinPasswordLength < 10) throw new InvalidOperationException("Auth:MinPasswordLength must be at least 10.");
    }
}
