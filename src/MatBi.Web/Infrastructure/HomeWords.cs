using MatBi.Core.Dashboards;
using MatBi.Infrastructure.Dashboards;

namespace MatBi.Web.Infrastructure;

/// <summary>A line of a start page in words, the same in MatBi and for a shell.</summary>
/// <param name="Value">Null: there is no number, <paramref name="More"/> says why.</param>
public sealed record HomeWords(string Title, string? Value, string? More, bool Failed, string Url, string Place)
{
    public static HomeWords Of(HomeLine line)
    {
        ArgumentNullException.ThrowIfNull(line);
        var url = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"/w/{line.Workspace}/dashboards/{line.Dashboard}");
        if (line.Tile is not { } tile)
        {
            return new HomeWords(line.Name, null, null, false, url, line.Name);
        }

        var view = new TileView(tile, line.Names, new TilePlace("", null), line.Data, line.Problem is { } problem ? T(problem.Key, [.. problem.Values]) : null);
        var title = tile.Title is null && line.Data is null ? line.Name : view.Name; // without its numbers nobody knows what they are called
        return view.Problem is { } why ? new HomeWords(title, null, why, true, url, line.Name)
            : view.Value is null ? new HomeWords(title, null, T("Home.Nothing"), false, url, line.Name)
            : new HomeWords(title, view.TextOf(view.Value), tile.Kind == TileKind.Gauge ? view.Reached is { } reached ? T("Tile.Reached", TileView.Share(reached)) : null : view.Change is { } change ? $"{change} {T("Tile.Than." + view.Data.Compare)}" : view.Sub, false, url, line.Name);

        static string T(string key, params object[] values) => PageTexts.Get(key, values);
    }
}
