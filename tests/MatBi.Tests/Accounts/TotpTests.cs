using MatBi.Infrastructure.Accounts;

namespace MatBi.Tests.Accounts;

/// <summary>The six digits of the authenticator app.</summary>
public sealed class TotpTests
{
    /// <summary>The key of RFC 6238, the text 12345678901234567890.</summary>
    private const string Key = "GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ";

    private static readonly DateTimeOffset Now = DateTimeOffset.FromUnixTimeSeconds(1_800_000_015);

    /// <summary>The standard lists eight digits; an app shows the last six of them.</summary>
    [Theory]
    [InlineData(59, "287082")]
    [InlineData(1_111_111_109, "081804")]
    [InlineData(1_111_111_111, "050471")]
    [InlineData(1_234_567_890, "005924")]
    [InlineData(2_000_000_000, "279037")]
    [InlineData(20_000_000_000, "353130")]
    public void The_codes_are_those_of_the_standard(long seconds, string code) => Assert.Equal(code, Totp.CodeAt(Key, DateTimeOffset.FromUnixTimeSeconds(seconds)));

    [Theory]
    [InlineData(-60, false)]
    [InlineData(-30, true)]
    [InlineData(0, true)]
    [InlineData(30, true)]
    [InlineData(60, false)]
    public void A_phone_may_be_one_step_early_or_late(int seconds, bool right)
    {
        var time = Now.AddSeconds(seconds);
        Assert.Equal(right ? time.ToUnixTimeSeconds() / 30 : null, Totp.Check(Key, Totp.CodeAt(Key, time), 0, Now));
    }

    [Fact]
    public void A_step_that_was_used_and_every_older_one_no_longer_count()
    {
        var step = Now.ToUnixTimeSeconds() / 30;
        Assert.Null(Totp.Check(Key, Totp.CodeAt(Key, Now), step, Now));
        Assert.Null(Totp.Check(Key, Totp.CodeAt(Key, Now.AddSeconds(-30)), step, Now));
        Assert.Equal(step + 1, Totp.Check(Key, Totp.CodeAt(Key, Now.AddSeconds(30)), step, Now));
    }

    [Fact]
    public void A_blank_in_the_middle_does_no_harm()
    {
        var code = Totp.CodeAt(Key, Now);
        Assert.NotNull(Totp.Check(Key, $" {code[..3]} {code[3..]} ", 0, Now));
    }

    [Fact]
    public void Anything_but_six_digits_is_wrong()
    {
        var code = Totp.CodeAt(Key, Now);
        foreach (var text in new[] { "", "abcdef", code[..5], code + "0", "0" + code })
        {
            Assert.Null(Totp.Check(Key, text, 0, Now));
        }
    }

    [Fact]
    public void Every_key_is_new_and_has_160_bits()
    {
        var (one, two) = (Totp.NewSecret(), Totp.NewSecret());
        Assert.NotEqual(one, two);
        Assert.Matches("^[A-Z2-7]{32}$", one);
    }

    [Fact]
    public void The_app_shows_whose_code_it_is() =>
        Assert.Equal($"otpauth://totp/MatBi:anna%2Btest%40example.com?secret={Key}&issuer=MatBi", Totp.Address(Key, "anna+test@example.com"));
}
