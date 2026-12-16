using LandBase.SharedKernel;
using Microsoft.AspNetCore.Identity;

namespace LandBase.Platform.Identity;

/// <summary>PBKDF2 (ASP.NET Core Identity v3 format: HMAC-SHA512, random salt) – no custom cryptography.</summary>
public sealed class PasswordService(AuthOptions options)
{
    private static readonly PasswordHasher<object> Hasher = new();
    private static readonly object Subject = new();
    // Verified when the user does not exist, so an unknown user name costs the same time as a wrong password.
    private static readonly string DummyHash = Hasher.HashPassword(Subject, Guid.NewGuid().ToString("N"));

    public string Hash(string password) => Hasher.HashPassword(Subject, password);

    public (bool Ok, bool NeedsRehash) Verify(string? hash, string password)
    {
        var r = Hasher.VerifyHashedPassword(Subject, hash ?? DummyHash, password);
        return hash is null ? (false, false) : (r != PasswordVerificationResult.Failed, r == PasswordVerificationResult.SuccessRehashNeeded);
    }

    public void EnsurePolicy(string password, string userName)
    {
        var errors = new List<string>();
        if (password.Length < options.MinPasswordLength) errors.Add($"Mật khẩu phải có ít nhất {options.MinPasswordLength} ký tự.");
        if (!password.Any(char.IsLetter) || !password.Any(char.IsDigit)) errors.Add("Mật khẩu phải có cả chữ và số.");
        if (userName.Length >= 3 && password.Contains(userName, StringComparison.OrdinalIgnoreCase))
            errors.Add("Mật khẩu không được chứa tên đăng nhập.");
        if (errors.Count > 0) throw new ValidationException(errors[0], new Dictionary<string, string[]> { ["password"] = [.. errors] });
    }
}
