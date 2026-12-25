using System.Globalization;
using MatBi.Core.Common;
using MatBi.Core.Data;
using MatBi.Core.Enums;
using MatBi.Core.Model;
using MatBi.Core.Reports;
using MatBi.Infrastructure.Alarms;
using MatBi.Infrastructure.Reports;

namespace MatBi.Web.Infrastructure;

/// <summary>Values of tables the way a person writes them in the language of the page.</summary>
public static class Cells
{
    /// <param name="decimals">How many places a decimal number gets, see <see cref="Decimals"/>.</param>
    public static string Text(object? value, int decimals = -1)
    {
        var german = PageTexts.Language == Languages.German;
        return value switch
        {
            null => "",
            bool yes => PageTexts.Get(yes ? "Data.Yes" : "Data.No"),
            long whole => whole.ToString(CultureInfo.InvariantCulture), // no points: it may be a number of an order or a year
            decimal exact => exact.ToString(decimals < 0 ? "#,##0.##########" : "N" + decimals.ToString(CultureInfo.InvariantCulture), Culture),
            DateOnly day => day.ToString(german ? "dd.MM.yyyy" : "yyyy-MM-dd", CultureInfo.InvariantCulture),
            DateTime moment => moment.ToString((german ? "dd.MM.yyyy" : "yyyy-MM-dd") + (moment.Second == 0 ? " HH:mm" : " HH:mm:ss"), CultureInfo.InvariantCulture),
            _ => value.ToString() ?? "",
        };
    }

    /// <summary>A value of a dimension: a date by its step, nothing entered in words.</summary>
    public static string Key(object? value, TimeGranularity grain = TimeGranularity.None) => value is null ? PageTexts.Get("Explore.NoValue") : value is not DateOnly day ? Text(value) : grain switch
    {
        TimeGranularity.Year => day.ToString("yyyy", CultureInfo.InvariantCulture),
        TimeGranularity.Quarter => $"Q{(day.Month + 2) / 3} {day.Year}",
        TimeGranularity.Month => day.ToString("MMM yyyy", Culture),
        TimeGranularity.Week => PageTexts.Get("Explore.Week", ISOWeek.GetWeekOfYear(day.ToDateTime(default)), ISOWeek.GetYear(day.ToDateTime(default))),
        _ => Text(day),
    };

    /// <summary>A value with the format of its measure. Nothing there is a dash, not a zero.</summary>
    public static string Number(ResultMeasure measure, object? value)
    {
        ArgumentNullException.ThrowIfNull(measure);
        return value switch
        {
            null => "–",
            decimal number => NumberFormatter.Format(number, measure.Format, measure.Decimals, measure.Currency, Culture),
            _ => Text(value),
        };
    }

    /// <summary>A number with at most so many places.</summary>
    public static string Plain(decimal number, int decimals) => Math.Round(number, decimals, MidpointRounding.AwayFromZero).ToString("#,##0." + new string('#', decimals), Culture);

    public static string Heading(ResultDimension dimension)
    {
        ArgumentNullException.ThrowIfNull(dimension);
        return dimension.Grain == TimeGranularity.None ? dimension.Name : $"{dimension.Name} ({PageTexts.Get("Grain." + dimension.Grain)})";
    }

    internal static CultureInfo Culture => CultureInfo.GetCultureInfo(PageTexts.Language == Languages.German ? "de-DE" : "en-GB");

    /// <summary>A value for a field of a form, in the notation the service reads it with again.</summary>
    public static string? Input(object? value, Notation notation)
    {
        var german = notation == Notation.Automatic ? PageTexts.Language == Languages.German : notation == Notation.German;
        return value switch
        {
            null => null,
            decimal exact => exact.ToString("0.############################", CultureInfo.GetCultureInfo(german ? "de-DE" : "en-GB")),
            _ => Values.Text(value),
        };
    }

    /// <summary>The places of a column, so that its decimal signs stand below each other: as many as the longest number shown needs, one alone becomes two.</summary>
    public static int Decimals(IEnumerable<object?> column)
    {
        var most = column.OfType<decimal>().Select(x => (int)(x / 1.0000000000000000000000000000m).Scale).DefaultIfEmpty().Max();
        return most == 1 ? 2 : Math.Min(most, 10);
    }

    public static bool IsNumber(ColumnType type) => type is ColumnType.Whole or ColumnType.Decimal;

    /// <summary>A long text in a cell ends in dots; the whole one stands in the title.</summary>
    public static string Short(string text) => text.Length > 120 ? text[..120] + "…" : text;

    public static string SourceIcon(SourceKind kind) => kind switch { SourceKind.File => "file-text", SourceKind.Web => "globe", SourceKind.App => "apps", SourceKind.Drive => "cloud", _ => "database" };

    public static string TableIcon(TableKind kind) => kind switch { TableKind.Own => "edit", TableKind.Calendar => "calendar", TableKind.Calculated => "calculator", _ => "table" };

    /// <summary>The colour of a state.</summary>
    public static string Pill(RunState state) => state switch { RunState.Done => "mat-pill--ok", RunState.Failed => "mat-pill--error", RunState.Running => "mat-pill--info", _ => "mat-pill--warn" };

    public static string Pill(DeliveryState state) => state switch { DeliveryState.Sent => "mat-pill--ok", DeliveryState.Failed => "mat-pill--error", DeliveryState.Waiting => "mat-pill--info", _ => "mat-pill--warn" };

    public static string Pill(AlarmView alarm)
    {
        ArgumentNullException.ThrowIfNull(alarm);
        return alarm.Paused ? "" : alarm.Problem is not null ? "mat-pill--warn" : alarm.Mine is { Active: true } ? "mat-pill--error" : alarm.Mine is { Value: not null } ? "mat-pill--ok" : alarm.Due ? "mat-pill--info" : "";
    }

    /// <summary>How an alarm stands for whoever looks.</summary>
    public static string State(AlarmView alarm)
    {
        ArgumentNullException.ThrowIfNull(alarm);
        return PageTexts.Get(alarm.Paused ? "Report.Paused" : alarm.Problem is not null ? "Alarm.Broken" : alarm.Mine is { Active: true } ? "Alarm.Active" : alarm.Mine is { Value: not null } ? "Alarm.Calm"
            : alarm.Due ? "Alarm.Checking" : alarm.CheckedAt is null ? "Alarm.NotYet" : alarm.Measure is null || alarm.Mine is not null ? "Alarm.NoValue" : "Alarm.Others");
    }

    /// <summary>What an alarm waits for: "Umsatz über 1.000 €".</summary>
    public static string Watches(AlarmView alarm)
    {
        ArgumentNullException.ThrowIfNull(alarm);
        return alarm.Measure is not { } measure ? PageTexts.Get("Alarm.NoValue") : $"{measure.Name} {AlarmTexts.Rule(Culture.TwoLetterISOLanguageName, alarm.Rule, alarm.Limit, measure)}";
    }

    /// <summary>How a report went: "3 gesendet · 1 ausgelassen".</summary>
    public static string Sent(ReportRunView run)
    {
        ArgumentNullException.ThrowIfNull(run);
        var parts = run.State == RunState.Running ? [] : new[] { (run.Sent, "Report.Count.Sent"), (run.Waiting, "Report.Count.Waiting"), (run.Skipped, "Report.Count.Skipped"), (run.Failed, "Report.Count.Failed") }.Where(x => x.Item1 > 0).ToList();
        return parts.Count == 0 ? PageTexts.Get("RunState." + run.State) : string.Join(" · ", parts.Select(x => PageTexts.Get(x.Item2, x.Item1)));
    }
}
