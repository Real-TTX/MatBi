namespace MatBi.Web.Infrastructure;

/// <summary>A short list: searched, sorted by name and paged here, not in the database. Toolbar, lines, empty state and pager fit together.</summary>
public sealed class ListView<TLine>
{
    private const int PageSize = 50;

    /// <param name="request">Carries search, order and page.</param>
    /// <param name="all">Everything the person may see.</param>
    /// <param name="name">What the list is sorted by.</param>
    /// <param name="text">What the search looks through.</param>
    /// <param name="key">The texts: <c>key.One</c>, <c>key.Many</c> and <c>key.Search</c>.</param>
    public ListView(HttpRequest request, IReadOnlyList<TLine> all, Func<TLine, string> name, Func<TLine, string?> text, (string One, string Many, string Search) key)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(all);
        var search = ListQuery.Text(request, "q");
        var descending = ListQuery.Descending(request);
        var found = all.Where(x => search is null || $"{name(x)} {text(x)}".Contains(search, StringComparison.CurrentCultureIgnoreCase)).ToList();
        var ordered = descending ? found.OrderByDescending(name, StringComparer.CurrentCultureIgnoreCase) : found.OrderBy(name, StringComparer.CurrentCultureIgnoreCase);
        var page = Math.Min(ListQuery.Page(request), Math.Max(1, (found.Count + PageSize - 1) / PageSize));
        Lines = [.. ordered.Skip((page - 1) * PageSize).Take(PageSize)];
        Toolbar = new ToolbarModel
        {
            Id = "list",
            Action = request.Path,
            Label = key.Many,
            Search = search,
            SearchPlaceholder = key.Search,
            SortOptions = [new SortOption("name", PageTexts.Get("Page.Name"))],
            Sort = "name",
            Descending = descending,
            DefaultSort = "name",
            AscendingLabel = PageTexts.Get("Page.Ascending"),
            DescendingLabel = PageTexts.Get("Page.Descending"),
            Total = all.Count,
            Matching = found.Count,
            Noun = key.Many,
            NounOne = key.One,
        };
        Pager = new PagerModel { Page = page, PageSize = PageSize, Total = found.Count, Url = Toolbar.UrlWithPage };
    }

    public IReadOnlyList<TLine> Lines { get; }

    public ToolbarModel Toolbar { get; }

    public PagerModel Pager { get; }

    /// <summary>What stands there when the search finds nothing.</summary>
    public EmptyStateModel Nothing(string icon) => new(icon, PageTexts.Get("Page.NothingFound"), PageTexts.Get("Page.NothingFound.Text"), false, ResetUrl: Toolbar.UrlReset());
}
