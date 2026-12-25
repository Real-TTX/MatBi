using System.Globalization;
using MatBi.Infrastructure.Dashboards;
using MatBi.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatBi.Web.Pages.Links;

/// <summary>The tiles of a dashboard behind a link.</summary>
[NeedsLink]
public sealed class DataModel(DashboardService dashboards, TileService tiles, ILogger<DataModel> log) : BoardDataPage(dashboards, tiles, log)
{
    [BindProperty(SupportsGet = true)]
    public string Token { get; set; } = "";

    protected override string Home => "/s/" + Uri.EscapeDataString(Token);

    /// <summary>There is only the published version. Any other number asks the page to load itself anew.</summary>
    protected override Task<DashboardContent> ContentAsync() =>
        Visitor.Link!.Content is { } content && (string.IsNullOrEmpty(Version) || Version == content.Number?.ToString(CultureInfo.InvariantCulture)) ? Task.FromResult(content) : throw new ConflictException();
}
