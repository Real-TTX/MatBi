using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;

namespace MatBi.Infrastructure.Accounts;

/// <summary>The six digits of an authenticator app (RFC 6238, SHA-1, 30 seconds).</summary>
internal static class Totp
{
    private const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
    private const int Seconds = 30;

    /// <summary>Codes of one step before and after count as well, because phones are a little early or late.</summary>
    private const int Drift = 1;

    public static string NewSecret() => ToBase32(RandomNumberGenerator.GetBytes(20));

    /// <summary>The time step the code belongs to, or nothing. A step at or before <paramref name="lastStep"/> was used already.</summary>
    public static long? Check(string secret, string code, long lastStep, DateTimeOffset now)
    {
        var digits = new string([.. code.Where(char.IsAsciiDigit)]);
        if (digits.Length != 6)
        {
            return null;
        }

        var key = FromBase32(secret);
        var step = now.ToUnixTimeSeconds() / Seconds;
        long? found = null;
        for (var candidate = step - Drift; candidate <= step + Drift; candidate++)
        {
            // always walks the whole window, so the time does not tell which one it was
            var same = CryptographicOperations.FixedTimeEquals(System.Text.Encoding.ASCII.GetBytes(Code(key, candidate)), System.Text.Encoding.ASCII.GetBytes(digits));
            if (same && candidate > lastStep && found is null)
            {
                found = candidate;
            }
        }

        return found;
    }

    public static string CodeAt(string secret, DateTimeOffset time) => Code(FromBase32(secret), time.ToUnixTimeSeconds() / Seconds);

    /// <summary>What the QR code holds.</summary>
    public static string Address(string secret, string account) =>
        $"otpauth://totp/{Uri.EscapeDataString("MatBi")}:{Uri.EscapeDataString(account)}?secret={secret}&issuer=MatBi";

    private static string Code(byte[] key, long step)
    {
        Span<byte> counter = stackalloc byte[8];
        BinaryPrimitives.WriteInt64BigEndian(counter, step);
#pragma warning disable CA5350 // the standard asks for SHA-1, authenticator apps know nothing else for sure
        var hash = HMACSHA1.HashData(key, counter);
#pragma warning restore CA5350
        var offset = hash[^1] & 0x0F;
        var number = BinaryPrimitives.ReadInt32BigEndian(hash.AsSpan(offset, 4)) & 0x7FFFFFFF;
        return (number % 1_000_000).ToString("D6", CultureInfo.InvariantCulture);
    }

    private static string ToBase32(byte[] bytes)
    {
        var text = new System.Text.StringBuilder();
        int buffer = 0, bits = 0;
        foreach (var value in bytes)
        {
            buffer = (buffer << 8) | value;
            bits += 8;
            while (bits >= 5)
            {
                bits -= 5;
                text.Append(Alphabet[(buffer >> bits) & 31]);
            }

            buffer &= (1 << bits) - 1;
        }

        if (bits > 0)
        {
            text.Append(Alphabet[(buffer << (5 - bits)) & 31]);
        }

        return text.ToString();
    }

    private static byte[] FromBase32(string text)
    {
        var bytes = new List<byte>();
        int buffer = 0, bits = 0;
        foreach (var letter in text)
        {
            buffer = (buffer << 5) | Alphabet.IndexOf(letter, StringComparison.Ordinal);
            bits += 5;
            if (bits >= 8)
            {
                bits -= 8;
                bytes.Add((byte)(buffer >> bits));
                buffer &= (1 << bits) - 1;
            }
        }

        return [.. bytes];
    }
}
