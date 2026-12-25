using System.Globalization;
using MatBi.Core.Data;
using MatBi.Core.Rights;
using MatBi.Infrastructure.Imports;
using MatBi.Infrastructure.Sources;
using MatBi.Infrastructure.Tables;
using MatBi.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatBi.Web.Pages.Workspace.Imports;

/// <summary>Makes an import for a source (<c>/imports/new/edit?from=3</c>) or changes one, with a look at the first rows.</summary>
[NeedsLevel(WorkspaceLevel.Edit)]
public sealed class EditModel(ImportService imports, DataSourceService sources, TableService tables) : PlanPage
{
    [BindProperty(SupportsGet = true)]
    public string Import { get; set; } = "";

    [BindProperty(SupportsGet = true)]
    public long From { get; set; }

    [BindProperty]
    public string? Name { get; set; }

    [BindProperty]
    public string? TableName { get; set; }

    [BindProperty]
    public string What { get; set; } = "table";

    [BindProperty]
    public string? Table { get; set; }

    [BindProperty]
    public string? Query { get; set; }

    [BindProperty]
    public string? Sheet { get; set; }

    [BindProperty]
    public string? Path { get; set; }

    [BindProperty]
    public string? Separator { get; set; }

    [BindProperty]
    public bool NoHeader { get; set; }

    [BindProperty]
    public LoadMode Mode { get; set; }

    [BindProperty]
    public string? NewBy { get; set; }

    [BindProperty]
    public string? KeyBy { get; set; }

    [BindProperty]
    public uint Version { get; set; }

    public bool Fresh => Import == "new";

    public string Title { get; private set; } = "";

    public SourceView? Source { get; private set; }

    /// <summary>For a new import without a source: what there is to choose from.</summary>
    public IReadOnlyList<SourceView> Sources { get; private set; } = [];

    public IReadOnlyList<Choice>? Parts { get; private set; }

    public IReadOnlyList<Choice>? Columns { get; private set; }

    public Preview? Preview { get; private set; }

    public bool IsDatabase => Source?.Kind is SourceKind.Postgres or SourceKind.SqlServer or SourceKind.MySql;

    public IReadOnlyList<Choice> Modes { get; } = [.. Enum.GetValues<LoadMode>().Select(x => new Choice(x.ToString(), T("LoadMode." + x), T("LoadMode." + x + ".Text")))];

    public override IReadOnlyList<Schedule> Kinds => [Schedule.ByHand, Schedule.Minutes, Schedule.Daily, Schedule.Weekly];

    public IReadOnlyList<Choice> Separators { get; } = [new("", T("Import.Separator.Auto")), new(";", ";"), new(",", ","), new("tab", "Tab"), new("|", "|")];

    public IReadOnlyList<Choice> WhatChoices { get; } = [new("table", T("Import.What.Table")), new("query", T("Import.What.Query"))];

    private long Id => long.TryParse(Import, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : 0;

    public Task OnGetAsync() => LoadAsync(true);

    public async Task<IActionResult> OnPostAsync()
    {
        var id = 0L;
        var done = await TryAsync(async () =>
        {
            id = await imports.SaveAsync(Person, Workspace.Id, Known(), Form(), Ct);
            if (Fresh)
            {
                await imports.StartAsync(Person, Workspace.Id, id, Ct);
            }
        });
        if (done)
        {
            Flash(T("Page.Saved"));
            return Redirect(Here("/imports/" + id));
        }

        await LoadAsync(Conflicted);
        return Page();
    }

    public async Task<IActionResult> OnPostPreviewAsync()
    {
        await TryAsync(async () => Preview = await sources.PreviewAsync(Person, Workspace.Id, From, Read(), Ct));
        await LoadAsync(false);
        return Page();
    }

    public async Task<IActionResult> OnPostDeleteAsync()
    {
        ModelState.Clear();
        if (await TryAsync(() => imports.DeleteAsync(Person, Workspace.Id, Known(), Ct)))
        {
            Flash(T("Page.Deleted"));
            return Redirect(Here("/imports"));
        }

        await LoadAsync(true);
        return Page();
    }

    private long Known() => Fresh || Id > 0 ? Id : throw new NotFoundException();

    private ReadSettings Read() => What == "query"
        ? new ReadSettings { Query = Query, Sheet = Sheet, Path = Path, Separator = Separator == "tab" ? "\t" : Separator, NoHeader = NoHeader }
        : new ReadSettings { Table = Table, Sheet = Sheet, Path = Path, Separator = Separator == "tab" ? "\t" : Separator, NoHeader = NoHeader };

    private ImportForm Form() => new(Name, From, TableName, Read(), Mode, NewBy, KeyBy, ReadPlan(), Version);

    private async Task LoadAsync(bool values)
    {
        if (!Fresh)
        {
            var import = await imports.OpenAsync(Person, Workspace.Id, Known(), Ct);
            Title = import.Name;
            From = values || From == 0 ? import.SourceId : From;
            Columns = [.. (await tables.ColumnsAsync(Person, Workspace.Id, import.TableId, Ct)).Where(x => !x.Calculated && x.Type is not (ColumnType.Text or ColumnType.YesNo)).Select(x => new Choice(x.SourceName, x.Name))];
            if (values)
            {
                (Name, Table, Query, Sheet, Path, Separator, NoHeader) = (import.Name, import.Read.Table, import.Read.Query, import.Read.Sheet, import.Read.Path, import.Read.Separator == "\t" ? "tab" : import.Read.Separator, import.Read.NoHeader);
                (What, Mode, NewBy, KeyBy, Version) = (import.Read.Query is null ? "table" : "query", import.Mode, import.NewBy, import.KeyBy, import.Version);
                Show(import.Plan);
            }
        }

        if (From == 0)
        {
            Sources = await sources.ListAsync(Person, Workspace.Id, Ct);
            return;
        }

        Source = await sources.OpenAsync(Person, Workspace.Id, From, Ct);
        if (Fresh && values)
        {
            Name = Source.Name;
            if (Source.Kind == SourceKind.Drive)
            {
                (Schedule, EveryMinutes) = (Schedule.Minutes, 15); // only a look; the file is read when it is a new one
            }
        }

        try
        {
            Parts = (await sources.PartsAsync(Person, Workspace.Id, From, Ct))?.Select(x => new Choice(x, x)).ToList();
        }
        catch (RuleException ex)
        {
            AddError(null, T(ex.Key, [.. ex.Values])); // the name of a table can still be typed
        }
    }
}
