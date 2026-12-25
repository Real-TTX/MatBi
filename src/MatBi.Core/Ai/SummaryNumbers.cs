using System.Globalization;
using System.Text.RegularExpressions;

namespace MatBi.Core.Ai;

/// <summary>
/// The guard of a text the AI has written about numbers: each number in it has to stand in what the AI was given, as the same value. It may drop a sign ("fell by 5 %") but not add one, and it may
/// not write numbers as words, because those could be anything. Rounding, adding up and comparing are the work of MatBi, not of the AI.
/// </summary>
public static partial class SummaryNumbers
{
    private static readonly string[] Thousands = ["k", "tsd", "tausend", "thousand"], Millions = ["m", "mio", "mill", "million", "millionen", "millions"], Billions = ["bn", "mrd", "milliarde", "milliarden", "billion", "billions"];

    /// <summary>Different ways to write the same currency.</summary>
    private static readonly string[][] Currencies = [["€", "eur", "euro", "euros"], ["$", "usd", "dollar", "dollars"], ["£", "gbp"], ["¥", "jpy", "yen"], ["chf", "franken"]];

    /// <summary>The numbers and currencies of a text that do not stand in the data, as they were written.</summary>
    /// <param name="german">Whether 1.234,5 or 1,234.5 is meant, in the text and in the data.</param>
    public static IReadOnlyList<string> Invented(string text, IEnumerable<string> data, bool german)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(data);
        var known = new HashSet<string>(StringComparer.Ordinal);
        foreach (var one in data)
        {
            foreach (var number in Read(one, german))
            {
                known.Add(number.Key);
                known.Add(number.Key.TrimStart('-'));
            }

            foreach (Match day in Day().Matches(one))
            {
                known.UnionWith(day.Groups.Cast<Group>().Skip(1).Where(x => x.Success).Select(x => x.Value.TrimStart('0'))); // 31.12.2026 may become "2026"
            }

            known.UnionWith(Word().Matches(one).Select(x => x.Value.ToLowerInvariant()));
            known.UnionWith(Currency().Matches(one).Select(x => Kind(x.Value)));
        }

        return [.. Read(text, german).Where(x => !known.Contains(x.Key)).Select(x => x.Written).Concat(Word().Matches(Number().Replace(text, " ")).Where(x => !known.Contains(x.Value.ToLowerInvariant())).Select(x => x.Value))
            .Concat(Currency().Matches(text).Where(x => !known.Contains(Kind(x.Value))).Select(x => x.Value)).Distinct()];

        static string Kind(string written) => Currencies.First(x => x.Contains(written.ToLowerInvariant()))[0];
    }

    private static IEnumerable<(string Key, string Written)> Read(string text, bool german)
    {
        foreach (Match match in Number().Matches(text))
        {
            var written = match.Value.Trim();
            if (match.Groups["name"].Success)
            {
                yield return (match.Groups["name"].Value.ToUpperInvariant(), written); // Q1, KW12
                continue;
            }

            var digits = match.Groups["digits"].Value;
            if (Day().Match(digits) is { Success: true } day && day.Length == digits.Length)
            {
                yield return (digits, written);
                continue;
            }

            var (group, point) = german ? ('.', ',') : (',', '.');
            var plain = Blank().Replace(digits, "");
            // a group has three digits; anything else with that sign is no number of this language and counts only as it stands
            var regular = !plain.Contains(group, StringComparison.Ordinal) || Regex.IsMatch(plain, $@"^\d{{1,3}}(\{group}\d{{3}})+(\{point}\d+)?$", RegexOptions.CultureInvariant);
            if (!regular || !decimal.TryParse(plain.Replace(group.ToString(), "", StringComparison.Ordinal).Replace(point, '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value))
            {
                yield return (digits, written);
                continue;
            }

            var unit = match.Groups["unit"].Value.TrimEnd('.').ToLowerInvariant();
            var times = Thousands.Contains(unit) ? 1_000m : Millions.Contains(unit) ? 1_000_000m : Billions.Contains(unit) ? 1_000_000_000m : 1m;
            var key = (value * times / 1.000000000000000000000000000000m).ToString(CultureInfo.InvariantCulture);
            yield return ((match.Groups["sign"].Success && value != 0 ? "-" : "") + key + (match.Groups["share"].Success ? "%" : ""), written);
        }
    }

    [GeneratedRegex("""
        (?<name>\b\p{L}+\d[\p{L}\d]*)
        | (?:(?<=^|[\s(\[„“"':;=])(?<sign>[-−–])\s?)?
          (?<digits>\d{4}-\d{2}(?:-\d{2})?(?!\d)|\d+(?:[.,:/]\d+|[\u00a0\u202f]\d{3}(?!\d))*)
          (?:[\s\u00a0\u202f]*(?<share>%|Prozent\b|percent\b)
           |[\s\u00a0\u202f]*(?<unit>Tsd|Tausend|Mio|Millionen|Million|Mill|Mrd|Milliarden|Milliarde|thousand|millions|million|billions|billion|bn|k|m)\b)?
        """, RegexOptions.IgnorePatternWhitespace | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Number();

    /// <summary>A date, a month or a time, with its parts.</summary>
    [GeneratedRegex(@"(?<!\d)(?:(\d{4})-(\d{2})(?:-(\d{2}))?|(\d{1,2})\.(\d{1,2})\.(\d{4})|(\d{1,2})/(\d{1,2})/(\d{4})|(\d{1,2}):(\d{2}))(?!\d)", RegexOptions.CultureInvariant)]
    private static partial Regex Day();

    [GeneratedRegex(@"[€$£¥]|(?<!\p{L})(?:eur|euros?|usd|dollars?|gbp|jpy|yen|chf|franken)(?!\p{L})", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Currency();

    [GeneratedRegex(@"[\s\u00a0\u202f]", RegexOptions.CultureInvariant)]
    private static partial Regex Blank();

    /// <summary>Numbers, multiples and parts as words, in German and English. "Ein" and "one" stay free, they are mostly no numbers.</summary>
    [GeneratedRegex("""
        (?<!\p{L})(?:
        zwei|drei|vier|fünf|sechs|sieben|acht|neun|zehn|elf|zwölf|\p{L}*zehn|\p{L}*(?:zwanzig|dreißig|vierzig|fünfzig|sechzig|siebzig|achtzig|neunzig)|\p{L}*(?:hundert|tausend)|dutzend|million(?:en)?|milliarden?|
        hälfte|halb(?:e[rsnm]?)?|halbier\p{L}*|\p{L}*drittel|dreiviertel|viertel|fünftel|zehntel|doppelt\p{L}*|\p{L}*verdoppel\p{L}*|\p{L}*verdreifach\p{L}*|\p{L}*vervierfach\p{L}*|(?:zwei|drei|vier|fünf|zehn|viel)fache?[rsnm]?|
        two|three|four|five|six|seven|eight|nine|ten|eleven|twelve|\p{L}+teen|(?:twenty|thirty|forty|fifty|sixty|seventy|eighty|ninety)(?:-\p{L}+)?|hundreds?|thousands?|millions?|billions?|dozens?|
        half|halves|halved|thirds|twice|doubl(?:e|ed|es|ing)|tripl(?:e|ed|es|ing)|quadrupl\p{L}+|\p{L}+fold
        )(?!\p{L})
        """, RegexOptions.IgnorePatternWhitespace | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Word();
}
