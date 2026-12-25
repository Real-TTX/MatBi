using MatBi.Core.Alarms;
using MatBi.Core.Enums;

namespace MatBi.Tests.Sharing;

/// <summary>When a limit is crossed, and when it is quiet.</summary>
public sealed class AlarmRulesTests
{
    [Theory]
    [InlineData(AlarmRule.Above, 100, 101, null, true)]
    [InlineData(AlarmRule.Above, 100, 100, null, false)]
    [InlineData(AlarmRule.Below, 100, 99, null, true)]
    [InlineData(AlarmRule.Below, 100, 100, null, false)]
    [InlineData(AlarmRule.Below, 100, null, null, null)] // nothing there is not zero
    [InlineData(AlarmRule.Above, -5, 0, null, true)]
    [InlineData(AlarmRule.RisesBy, 10, 110, 100, true)]
    [InlineData(AlarmRule.RisesBy, 10, 109, 100, false)]
    [InlineData(AlarmRule.RisesBy, 10, 50, -100, true)] // up from a loss
    [InlineData(AlarmRule.RisesBy, 10, 110, null, null)]
    [InlineData(AlarmRule.RisesBy, 10, 110, 0, null)] // from nothing there is no percentage
    [InlineData(AlarmRule.FallsBy, 10, 90, 100, true)]
    [InlineData(AlarmRule.FallsBy, 10, 91, 100, false)]
    [InlineData(AlarmRule.FallsBy, 10, 200, 100, false)]
    [InlineData(AlarmRule.FallsBy, 10, null, 100, null)]
    public void A_limit_is_crossed_or_not_or_nobody_can_say(AlarmRule rule, int limit, int? value, int? before, bool? crossed) => Assert.Equal(crossed, AlarmRules.Judge(rule, limit, NumberFormat.Plain, value, before));

    [Fact]
    public void A_share_is_entered_as_people_read_it()
    {
        Assert.True(AlarmRules.Judge(AlarmRule.Above, 25, NumberFormat.Percent, 0.26m, null));
        Assert.False(AlarmRules.Judge(AlarmRule.Above, 25, NumberFormat.Percent, 0.24m, null));
        Assert.True(AlarmRules.Judge(AlarmRule.RisesBy, 25, NumberFormat.Percent, 0.25m, 0.20m)); // a change is one of the number, whatever it is written like
    }

    [Theory]
    [InlineData("22:00", "07:00", "Europe/Berlin", "2027-01-10T20:59:00", null)]
    [InlineData("22:00", "07:00", "Europe/Berlin", "2027-01-10T21:00:00", "2027-01-11T06:00:00")]
    [InlineData("22:00", "07:00", "Europe/Berlin", "2027-01-11T05:59:00", "2027-01-11T06:00:00")]
    [InlineData("22:00", "07:00", "Europe/Berlin", "2027-01-11T06:00:00", null)]
    [InlineData("22:00", "07:00", "Europe/Berlin", "2027-03-27T22:00:00", "2027-03-28T05:00:00")] // the night in which the clock goes forward
    [InlineData("22:00", "07:00", "Europe/Berlin", "2027-10-30T22:00:00", "2027-10-31T06:00:00")] // and the one in which it goes back
    [InlineData("22:00", "02:30", "Europe/Berlin", "2027-03-27T22:00:00", "2027-03-28T01:00:00")] // an end the clock skips
    [InlineData("12:00", "13:00", "America/New_York", "2027-07-01T16:30:00", "2027-07-01T17:00:00")]
    [InlineData("12:00", "12:00", "UTC", "2027-07-01T12:00:00", null)]
    public void The_quiet_hours_end_by_the_clock_on_the_wall(string from, string to, string zone, string now, string? end) =>
        Assert.Equal(end is null ? null : DateTime.Parse(end, null), AlarmRules.QuietUntil(TimeOnly.Parse(from, null), TimeOnly.Parse(to, null), zone, DateTime.SpecifyKind(DateTime.Parse(now, null), DateTimeKind.Utc)));

    [Fact]
    public void Without_quiet_hours_it_is_never_quiet() => Assert.Null(AlarmRules.QuietUntil(null, null, "Europe/Berlin", DateTime.UtcNow));
}
