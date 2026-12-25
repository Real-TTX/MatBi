using System.Globalization;

namespace MatBi.Web.Infrastructure;

/// <summary>The texts and dates of a page in the language of the request: <c>@T["Members.Title"]</c>, <c>@T.Stamp(line.At)</c>.</summary>
public sealed class PageTexts
{
    public string this[string key, params object?[] values] => Get(key, values);

    public static string Language => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;

    public static string Get(string key, params object?[] values) => TextCatalog.Get(Language, key, values);

    /// <summary>The singular or the plural: <c>Key.One</c>, else <c>Key</c> with the number in <c>{0}</c>.</summary>
    public string Count(int number, string key) => number == 1 ? this[key + ".One"] : this[key, UiHtml.Number(number)];

    public string Stamp(DateTimeOffset? time) => UiDates.Stamp(time?.UtcDateTime);

    /// <summary>Only the day.</summary>
    public string Date(DateTimeOffset? time) => time is { } value ? UiDates.Local(value.UtcDateTime).ToString(Language == Languages.German ? "dd.MM.yyyy" : "yyyy-MM-dd", CultureInfo.InvariantCulture) : "–";

    /// <summary>How long ago; for something that never happened "nie".</summary>
    public string Ago(DateTimeOffset? time) => time is { } value ? UiDates.Ago(value.UtcDateTime) : this["Page.Never"];
}
