using System.Globalization;
using MatBi.Core.Data;
using MatBi.Core.Enums;
using MatBi.Core.Model;
using MatBi.Core.Rights;
using MatBi.Infrastructure.Ai;
using MatBi.Infrastructure.Model;
using MatBi.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatBi.Web.Pages.Workspace.Measures;

/// <summary>One measure: what is put together, and how the number is written.</summary>
[NeedsLevel(WorkspaceLevel.Edit)]
public sealed class EditModel(ModelService models, ModelAi ai) : WorkspacePage
{
    /// <summary>What the measure shall say, in words for the AI.</summary>
    [BindProperty]
    public string? Wish { get; set; }

    /// <summary>Whether an AI is there to be asked.</summary>
    public bool MayAsk { get; private set; }

    /// <summary>The AI has just written the formula. Nothing is saved yet.</summary>
    public bool Written { get; private set; }

    [BindProperty(SupportsGet = true)]
    public string Line { get; set; } = "";

    [BindProperty]
    public string? Name { get; set; }

    [BindProperty]
    public string? Description { get; set; }

    [BindProperty]
    public MeasureKind Kind { get; set; } = MeasureKind.Sum;

    /// <summary>A column, or a table behind a <c>t</c> to count its rows.</summary>
    [BindProperty]
    public string? ColumnId { get; set; }

    [BindProperty]
    public string? CountId { get; set; }

    [BindProperty]
    public string? TableId { get; set; }

    [BindProperty]
    public string? NumeratorId { get; set; }

    [BindProperty]
    public string? DenominatorId { get; set; }

    [BindProperty]
    public string? Formula { get; set; }

    [BindProperty]
    public NumberFormat Format { get; set; } = NumberFormat.Plain;

    [BindProperty]
    public int Decimals { get; set; } = 2;

    [BindProperty]
    public string? Currency { get; set; }

    /// <summary>Whether MatAi may ask for it.</summary>
    [BindProperty]
    public bool ForAi { get; set; }

    [BindProperty]
    public uint Version { get; set; }

    public bool Fresh => Line == "new";

    public string Title { get; private set; } = "";

    public Catalog Catalog { get; private set; } = null!;

    public IReadOnlyList<Choice> Kinds { get; } = [.. Enum.GetValues<MeasureKind>().Select(x => new Choice(x.ToString(), T("MeasureKind." + x)))];

    public IReadOnlyList<Choice> Formats { get; } = [.. Enum.GetValues<NumberFormat>().Where(x => x != NumberFormat.Thousands).Select(x => new Choice(x.ToString(), T("NumberFormat." + x)))];

    public IReadOnlyList<Choice> Columns => QueryFields.Columns(Catalog, x => x.Type is not ColumnType.Text and not ColumnType.YesNo);

    /// <summary>What can be counted: the rows of a table, and the values of any column.</summary>
    public IReadOnlyList<Choice> Counted => [.. Tables.Select(x => new Choice("t" + x.Value, x.Label, T("Measure.Rows"))), .. QueryFields.Columns(Catalog)];

    public IReadOnlyList<Choice> Tables => [.. Catalog.Tables.Select(x => new Choice(x.Id.ToString(CultureInfo.InvariantCulture), x.Name))];

    public IReadOnlyList<Choice> Others => [.. Catalog.Measures.Where(x => x.Id != Id).Select(x => new Choice(x.Id.ToString(CultureInfo.InvariantCulture), x.Name, x.Table))];

    /// <summary>What a formula can name: the other measures.</summary>
    public IReadOnlyList<string> Names => [.. Others.Select(x => $"[{x.Label}]")];

    private long Id => long.TryParse(Line, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : 0;

    public Task OnGetAsync() => LoadAsync(true);

    public async Task<IActionResult> OnPostAsync()
    {
        var counts = Kind is MeasureKind.Count or MeasureKind.DistinctCount;
        var table = Kind == MeasureKind.Formula ? QueryFields.Optional(TableId) : Kind == MeasureKind.Count && CountId?.StartsWith('t') == true ? QueryFields.Optional(CountId[1..]) : null;
        var form = new MeasureForm(Name, Description, Kind, table, QueryFields.Optional(counts ? CountId : ColumnId), QueryFields.Optional(NumeratorId), QueryFields.Optional(DenominatorId), Formula, Format, Decimals, Currency, Version, ForAi);
        try
        {
            if (await TryAsync(() => models.SaveMeasureAsync(Person, Workspace.Id, Fresh ? 0 : Id == 0 ? throw new NotFoundException() : Id, form, Ct)))
            {
                Flash(T("Page.Saved"));
                return Redirect(Here("/measures"));
            }
        }
        finally
        {
            await LoadAsync(Conflicted);
        }

        if (counts && ModelState["ColumnId"] is { Errors: [var error, ..] })
        {
            ModelState.AddModelError("CountId", error.ErrorMessage);
            ModelState["ColumnId"]!.Errors.Clear();
        }

        return Page();
    }

    /// <summary>Puts the formula of the AI into the form. Saving it is up to the person.</summary>
    public async Task<IActionResult> OnPostDescribeAsync()
    {
        AiFormula? found = null;
        if (await TryAsync(async () => found = await ai.FormulaAsync(Person, Workspace.Id, Id, QueryFields.Optional(TableId), Wish, Ct)) && found is not null)
        {
            (Kind, Formula, Written) = (MeasureKind.Formula, found.Formula, true);
            Name = string.IsNullOrWhiteSpace(Name) ? found.Name : Name;
            ModelState.Clear(); // else the fields keep what was sent
        }

        await LoadAsync(false);
        return Page();
    }

    public async Task<IActionResult> OnPostDeleteAsync()
    {
        ModelState.Clear();
        if (await TryAsync(() => models.DeleteMeasureAsync(Person, Workspace.Id, Id, Ct)))
        {
            Flash(T("Page.Deleted"));
            return Redirect(Here("/measures"));
        }

        await LoadAsync(true);
        return Page();
    }

    private async Task LoadAsync(bool values)
    {
        Catalog = await models.CatalogAsync(Person, Workspace.Id, Ct);
        Title = T("Measure.New");
        MayAsk = Catalog.Tables.Count > 0 && await ai.IsAvailableAsync(Ct);
        if (Fresh)
        {
            return;
        }

        var row = await models.OpenMeasureAsync(Person, Workspace.Id, Id, Ct);
        Title = row.Name;
        if (values)
        {
            (Name, Description, Kind, Formula, Format, Decimals, Currency, ForAi, Version) = (row.Name, row.Description, row.Kind, row.Formula, row.Format, row.Decimals, row.Currency, row.ForAi, row.Version);
            (ColumnId, TableId, NumeratorId, DenominatorId) = (Text(row.ColumnId), Text(row.TableId), Text(row.NumeratorId), Text(row.DenominatorId));
            CountId = ColumnId ?? (TableId is { } table ? "t" + table : null);
        }
    }

    private static string? Text(long? id) => id?.ToString(CultureInfo.InvariantCulture);
}
