using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;

namespace MatBi.Infrastructure.Accounts;

/// <summary>Random tokens for cookies and links. The program hands out the token once; the database knows only its hash.</summary>
internal static class Secrets
{
    private const string CodeAlphabet = "23456789abcdefghjkmnpqrstuvwxyz";

    public static string NewToken() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));

    public static byte[] Hash(string token) => SHA256.HashData(Encoding.UTF8.GetBytes(token));

    /// <summary>A short name without letters that look alike.</summary>
    public static string NewCode(int length) => RandomNumberGenerator.GetString(CodeAlphabet, length);
}
