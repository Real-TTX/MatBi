using System.Globalization;
using MatBi.Core.Dashboards;
using MatBi.Core.Data;
using MatBi.Core.Model;

namespace MatBi.Web.Infrastructure;

/// <summary>The filters of a dashboard as fields of a normal form (<c>_FilterFields</c>), for a report that keeps them.</summary>
public static class FilterFields
{
    /// <summary>What the form says, as the fields of the address that <see cref="BoardState"/> reads.</summary>
    public static Dictionary<string, IReadOnlyList<string>> Read(DashboardDocument document, IFormCollection form)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(form);
        var fields = new Dictionary<string, IReadOnlyList<string>>();
        var open = new List<string>();
        foreach (var filter in document.Filters)
        {
            var name = "f." + filter.Id;
            IReadOnlyList<string> values = filter.Kind switch
            {
                FilterControl.List => [.. One(name).Split(BoardView.Between, StringSplitOptions.RemoveEmptyEntries).Select(x => x == BoardView.Nothing ? "" : x)],
                FilterControl.Range when One(name + ".from") + One(name + ".to") is { Length: > 0 } => [One(name + ".from") + ".." + One(name + ".to")],
                FilterControl.Period when One(name).Length > 0 => [One(name)],
                _ => [],
            };
            if (values.Count > 0 && !values.SequenceEqual(filter.Start))
            {
                fields[name] = values;
            }
            else if (values.Count == 0 && filter.Start.Count > 0)
            {
                open.Add(filter.Id); // taken back on purpose
            }
        }

        if (open.Count > 0)
        {
            fields["all"] = open;
        }

        return fields;

        string One(string name) => form[name].ToString().Trim();
    }

    /// <summary>The periods to choose from, with the days somebody has picked in the dashboard.</summary>
    public static IReadOnlyList<Choice> Periods(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var all = BoardView.Periods.Where(x => x.Value != nameof(PeriodKind.Between));
        return value.Contains("..", StringComparison.Ordinal) && FilterValues.Period(value) is var period ? [.. all, new Choice(value, BoardTexts.Period(new(0, period.Kind, period.From, period.To)))] : [.. all];
    }

    public static string Number(decimal? number) => number?.ToString(CultureInfo.InvariantCulture) ?? "";
}
