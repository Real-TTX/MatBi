using System.Reflection;
using MatBi.Core;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace MatBi.Infrastructure.Accounts;

/// <summary>Hashes passwords (PBKDF2 with SHA-512) and says which ones are too weak.</summary>
internal sealed class Passwords
{
    private static readonly Lazy<HashSet<string>> Common = new(ReadCommon);

    private readonly PasswordHasher<object> _hasher = new(Options.Create(new PasswordHasherOptions { IterationCount = 210_000 }));
    private readonly Lazy<string> _nobody;

    public Passwords() => _nobody = new Lazy<string>(() => Hash(Secrets.NewToken()));

    public string Hash(string password) => _hasher.HashPassword(this, password);

    public bool Check(string hash, string password) => _hasher.VerifyHashedPassword(this, hash, password) != PasswordVerificationResult.Failed;

    /// <summary>Takes as long as a real check. For addresses without an account, so that the time does not give them away.</summary>
    public void CheckNobody(string password) => Check(_nobody.Value, password);

    /// <exception cref="RuleException">The password is too weak.</exception>
    public static void Demand(string? password, string email, string field = "Password")
    {
        if (string.IsNullOrEmpty(password) || password.Length < Limits.MinPassword)
        {
            throw new RuleException("Rule.PasswordShort", field, Limits.MinPassword);
        }

        if (password.Length > Limits.Password)
        {
            throw new RuleException("Rule.PasswordLong", field, Limits.Password);
        }

        var plain = password.ToLowerInvariant();
        var name = EmailAddress.Normalize(email);
        var local = name.Split('@')[0];
        if (Common.Value.Contains(plain) || plain.Distinct().Count() < 4 || plain == name || (local.Length >= 5 && plain.Contains(local, StringComparison.Ordinal) && plain.Length < local.Length + 6)
            || IsRow(plain))
        {
            throw new RuleException("Rule.PasswordWeak", field);
        }
    }

    /// <summary>Like 1234567890 or abcdefghij.</summary>
    private static bool IsRow(string text)
    {
        var up = 0;
        var down = 0;
        for (var i = 1; i < text.Length; i++)
        {
            up += text[i] - text[i - 1] == 1 ? 1 : 0;
            down += text[i] - text[i - 1] == -1 ? 1 : 0;
        }

        return Math.Max(up, down) >= text.Length - 3;
    }

    private static HashSet<string> ReadCommon()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("MatBi.Infrastructure.Accounts.common-passwords.txt") ?? throw new InvalidOperationException("The list of passwords is missing.");
        using var reader = new StreamReader(stream);
        return [.. reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];
    }
}
