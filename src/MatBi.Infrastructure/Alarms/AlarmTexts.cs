using System.Globalization;
using MatBi.Core;
using MatBi.Core.Alarms;
using MatBi.Core.Common;
using MatBi.Core.Enums;
using MatBi.Core.Model;

namespace MatBi.Infrastructure.Alarms;

/// <summary>The words for an alarm, the same in the mail and in the app.</summary>
public static class AlarmTexts
{
    /// <summary>The limit as it was entered, with as many decimals as it has.</summary>
    public static string Limit(AlarmRule rule, decimal limit, ResultMeasure measure, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(measure);
        var digits = Math.Min(6, (int)(limit / 1.000000000000000000000000000000m).Scale);
        return AlarmRules.IsChange(rule) || measure.Format == NumberFormat.Percent ? NumberFormatter.Format(limit / 100, NumberFormat.Percent, digits, null, culture)
            : NumberFormatter.Format(limit, measure.Format == NumberFormat.Compact ? NumberFormat.Plain : measure.Format, Math.Max(digits, digits == 0 ? 0 : measure.Decimals), measure.Currency, culture);
    }

    /// <summary>What it waits for: "über 1.000 €", "steigt um mindestens 10 %".</summary>
    public static string Rule(string language, AlarmRule rule, decimal limit, ResultMeasure measure) =>
        TextCatalog.Get(language, "Alarm.Rule." + rule, Limit(rule, limit, measure, CultureInfo.GetCultureInfo(language)));

    /// <summary>What has happened, in one or two sentences.</summary>
    public static string Sentence(string language, Alarm alarm, ResultMeasure measure, AlarmState state)
    {
        ArgumentNullException.ThrowIfNull(alarm);
        ArgumentNullException.ThrowIfNull(state);
        var culture = CultureInfo.GetCultureInfo(language);
        string Number(decimal? value) => value is { } number ? NumberFormatter.Format(number, measure.Format, measure.Decimals, measure.Currency, culture) : "–";
        var change = AlarmRules.Change(state.Value, state.Before) is { } percent ? NumberFormatter.Format(Math.Abs(percent) / 100, NumberFormat.Percent, 1, null, culture) : "–";
        object[] values = [measure.Name, Number(state.Value), Limit(alarm.Rule, alarm.Limit, measure, culture), change, Number(state.Before)];
        return state.Active ? TextCatalog.Get(language, $"Alarm.Begins.{alarm.Rule}", values) : TextCatalog.Get(language, $"Alarm.Ends.{alarm.Rule}", values);
    }
}
