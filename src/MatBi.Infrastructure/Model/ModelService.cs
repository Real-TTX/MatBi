using MatBi.Core;
using MatBi.Core.Accounts;
using MatBi.Core.Data;
using MatBi.Core.Enums;
using MatBi.Core.Model;
using MatBi.Core.Rights;
using MatBi.Infrastructure.Accounts;
using MatBi.Infrastructure.Data;
using MatBi.Infrastructure.Loading;
using MatBi.Infrastructure.Tables;
using MatBi.Infrastructure.Workspaces;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace MatBi.Infrastructure.Model;

/// <summary>What a person can choose from: tables with their columns, and measures.</summary>
public sealed record Catalog(IReadOnlyList<CatalogTable> Tables, IReadOnlyList<MeasureView> Measures)
{
    /// <summary>What a simple measure is made of: a table, or a column with its table.</summary>
    public string NameOf(MeasureForm form) => Tables.Where(x => x.Id == form.TableId).Select(x => x.Name).Concat(Tables.SelectMany(x => x.Columns.Where(y => y.Id == form.ColumnId).Select(y => $"{x.Name} › {y.Name}"))).FirstOrDefault() ?? "";
}

public sealed record CatalogTable(long Id, string Name, TableKind Kind, IReadOnlyList<CatalogColumn> Columns);

public sealed record CatalogColumn(long Id, string Name, ColumnType Type, bool Calculated);

/// <param name="Formula">With names; null for those who only look.</param>
/// <param name="Table">Whose rows it puts together, for a list.</param>
public sealed record MeasureView(long Id, string Name, string? Description, MeasureKind Kind, long? TableId, string? Table, long? ColumnId, string? Column, long? NumeratorId, long? DenominatorId, string? Formula,
    NumberFormat Format, int Decimals, string? Currency, uint Version, bool ForAi = false);

public sealed record MeasureForm(string? Name, string? Description, MeasureKind Kind, long? TableId, long? ColumnId, long? NumeratorId, long? DenominatorId, string? Formula, NumberFormat Format, int Decimals, string? Currency, uint Version, bool ForAi = false);

/// <param name="Problem">The key of the text that says why it cannot be used.</param>
public sealed record RelationshipView(long Id, long FromTableId, string FromTable, long FromColumnId, string FromColumn, long ToTableId, string ToTable, long ToColumnId, string ToColumn, string? Problem, uint Version);

public sealed record RelationshipForm(long FromColumnId, long ToColumnId, uint Version);

public sealed record FormulaColumnForm(string? Name, string? Formula, bool Hidden, uint Version);

/// <summary>Relationships, measures and calculated columns: what makes a model out of tables.</summary>
public sealed class ModelService(MatBiDbContext db, WorkspaceService workspaces)
{
    /// <summary>What the person may put into a query. Hidden columns and closed tables are not in it.</summary>
    public async Task<Catalog> CatalogAsync(Person person, long workspace, CancellationToken cancel = default) =>
        await CatalogAsync(Reading.Of(person, workspace, (await workspaces.OpenAsync(person, workspace, cancel: cancel)).Level), cancel);

    /// <param name="reading">Of a dashboard that is open. Whoever has nothing else finds only what is in it, without the names of the tables.</param>
    public async Task<Catalog> CatalogAsync(Reading reading, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(reading);
        var model = await ModelSnapshot.LoadAsync(db, reading, cancel);
        return new Catalog(
            [.. model.Tables.Values.Where(x => model.IsOpen(x) && (reading.Inside || x.Columns.Any(model.IsOpen))).OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).Select(x => new CatalogTable(x.Id, model.NameOf(x), x.Kind,
                [.. x.Columns.Where(model.IsOpen).OrderBy(y => y.Position).ThenBy(y => y.Id).Select(y => new CatalogColumn(y.Id, y.Name, y.Type, y.Formula is not null))]))],
            [.. model.Measures.Values.Where(model.IsOpen).OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).Select(x => View(model, x)).Select(x => reading.Inside ? x : x with { Description = null, Table = null, Column = null, Formula = null })]);
    }

    public async Task<IReadOnlyList<RelationshipView>> RelationshipsAsync(Person person, long workspace, CancellationToken cancel = default)
    {
        var model = await EditAsync(person, workspace, cancel);
        return [.. model.Relationships.Select(x => new RelationshipView(x.Id, x.FromTableId, model.Tables[x.FromTableId].Name, x.FromColumnId, model.Columns[x.FromColumnId].Name,
            x.ToTableId, model.Tables[x.ToTableId].Name, x.ToColumnId, model.Columns[x.ToColumnId].Name, model.Problem(x), x.Version)).OrderBy(x => x.FromTable, StringComparer.CurrentCultureIgnoreCase).ThenBy(x => x.ToTable, StringComparer.CurrentCultureIgnoreCase)];
    }

    /// <param name="id">0 for a new one.</param>
    public async Task<long> SaveRelationshipAsync(Person person, long workspace, long id, RelationshipForm form, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(form);
        var model = await EditAsync(person, workspace, cancel);
        var before = id == 0 ? null : model.Relationships.SingleOrDefault(x => x.Id == id) ?? throw new NotFoundException();
        var (from, to) = Join(model, id, form);
        if (before is not null && (before.FromColumnId != from.Id || before.ToColumnId != to.Id))
        {
            await KeepRightsAsync(person, workspace, model, before, cancel);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancel);
        var table = model.TableOf(to);
        await TableRewriter.LockAsync(db, table, cancel); // no import puts other rows in place between the check and the end
        var (connection, inner) = TableRewriter.Connection(db);
        if (!await ModelChecks.IsUniqueAsync(connection, inner, table, to, cancel))
        {
            throw new RuleException("Join.KeyTwice", "ToColumnId");
        }

        var row = before is null ? new Relationship { WorkspaceId = workspace } : await db.Relationships.SingleAsync(x => x.Id == id, cancel);
        if (before is null)
        {
            db.Relationships.Add(row);
        }
        else
        {
            db.Entry(row).Property(x => x.Version).OriginalValue = form.Version;
        }

        (row.FromTableId, row.FromColumnId, row.ToTableId, row.ToColumnId, row.Problem, row.Version) = (from.DataTableId, from.Id, to.DataTableId, to.Id, null, form.Version + 1);
        await db.SaveAsync(cancel);
        await StaleAsync(workspace, cancel);
        await transaction.CommitAsync(cancel);
        return row.Id;
    }

    /// <summary>The two columns of a relationship, when nothing but their values can still speak against it.</summary>
    private static (DataColumn From, DataColumn To) Join(ModelSnapshot model, long id, RelationshipForm form)
    {
        var from = model.Columns.GetValueOrDefault(form.FromColumnId) ?? throw new RuleException("Rule.Choose", "FromColumnId");
        var to = model.Columns.GetValueOrDefault(form.ToColumnId) ?? throw new RuleException("Rule.Choose", "ToColumnId");
        if (from.DataTableId == to.DataTableId)
        {
            throw new RuleException("Join.SameTable", "ToColumnId");
        }

        if (from.Formula is not null || to.Formula is not null)
        {
            throw new RuleException("Join.CalculatedKey", from.Formula is not null ? "FromColumnId" : "ToColumnId");
        }

        if (!ModelSnapshot.Fits(from, to))
        {
            throw new RuleException("Join.KeyTypes", "ToColumnId");
        }

        if (model.Relationships.Any(x => x.Id != id && x.FromColumnId == from.Id && x.ToColumnId == to.Id))
        {
            throw new RuleException("Join.Twice", "ToColumnId");
        }

        // a way back would be a circle
        var others = new HashSet<long> { to.DataTableId };
        while (model.Relationships.Where(x => x.Id != id && others.Contains(x.FromTableId) && !others.Contains(x.ToTableId)).Select(x => x.ToTableId).ToList() is { Count: > 0 } more)
        {
            others.UnionWith(more);
        }

        if (others.Contains(from.DataTableId))
        {
            throw new RuleException("Join.Circle", "ToColumnId");
        }

        return (from, to);
    }

    /// <summary>Which of these relationships could be saved one after the other. One that stands the wrong way round is turned, one between tables that are connected already is left out.</summary>
    internal Task<IReadOnlyList<RelationshipView>> PossibleAsync(Person person, long workspace, IReadOnlyList<RelationshipForm> forms, CancellationToken cancel) =>
        QueryService.ReadAsync<IReadOnlyList<RelationshipView>>(db, () => EditAsync(person, workspace, cancel), async (model, connection) =>
        {
            var found = new List<RelationshipView>();
            foreach (var form in forms)
            {
                foreach (var way in new[] { form, new RelationshipForm(form.ToColumnId, form.FromColumnId, 0) })
                {
                    try
                    {
                        var (from, to) = Join(model, 0, way);
                        var (many, one) = (model.TableOf(from), model.TableOf(to));
                        var next = model.With(new Relationship { Id = -1 - found.Count, WorkspaceId = workspace, FromTableId = many.Id, FromColumnId = from.Id, ToTableId = one.Id, ToColumnId = to.Id });
                        if (model.Paths(one.Id, many.Id).Count == 0 && next.OneWay(many.Id, one.Id) && await ModelChecks.IsUniqueAsync(connection, null, one, to, cancel))
                        {
                            found.Add(new RelationshipView(0, many.Id, many.Name, from.Id, from.Name, one.Id, one.Name, to.Id, to.Name, null, 0));
                            model = next;
                            break;
                        }
                    }
                    catch (RuleException)
                    {
                        // not this way
                    }
                }
            }

            return found;
        }, cancel);

    /// <summary>Which of these measures could be saved and are not there yet.</summary>
    internal async Task<IReadOnlyList<MeasureForm>> PossibleAsync(Person person, long workspace, IReadOnlyList<MeasureForm> forms, CancellationToken cancel)
    {
        var model = await EditAsync(person, workspace, cancel);
        var there = model.Measures.Values.ToList();
        var found = new List<MeasureForm>();
        foreach (var form in forms)
        {
            var row = new Measure { Id = -1, WorkspaceId = workspace };
            try
            {
                Fill(model, row, form);
            }
            catch (RuleException)
            {
                continue;
            }

            if (there.Any(x => x.Name.Equals(row.Name, StringComparison.OrdinalIgnoreCase) || (x.Kind, x.DataTableId, x.ColumnId) == (row.Kind, row.DataTableId, row.ColumnId)))
            {
                continue;
            }

            there.Add(row);
            found.Add(form);
        }

        return found;
    }

    public async Task DeleteRelationshipAsync(Person person, long workspace, long id, CancellationToken cancel = default)
    {
        var model = await EditAsync(person, workspace, cancel);
        await KeepRightsAsync(person, workspace, model, model.Relationships.SingleOrDefault(x => x.Id == id) ?? throw new NotFoundException(), cancel);
        await db.Relationships.Where(x => x.Id == id).ExecuteDeleteAsync(cancel);
        await StaleAsync(workspace, cancel);
    }

    /// <summary>The measures of the workspace, those that no longer work too.</summary>
    public async Task<IReadOnlyList<MeasureView>> MeasuresAsync(Person person, long workspace, CancellationToken cancel = default)
    {
        var model = await EditAsync(person, workspace, cancel);
        return [.. model.Measures.Values.OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).Select(x => View(model, x))];
    }

    public async Task<MeasureView> OpenMeasureAsync(Person person, long workspace, long id, CancellationToken cancel = default) =>
        (await MeasuresAsync(person, workspace, cancel)).SingleOrDefault(x => x.Id == id) ?? throw new NotFoundException();

    /// <param name="id">0 for a new one.</param>
    public async Task<long> SaveMeasureAsync(Person person, long workspace, long id, MeasureForm form, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(form);
        var model = await EditAsync(person, workspace, cancel);
        var row = id == 0 ? new Measure { WorkspaceId = workspace } : await db.Measures.SingleOrDefaultAsync(x => x.WorkspaceId == workspace && x.Id == id, cancel) ?? throw new NotFoundException();
        if (id == 0)
        {
            db.Measures.Add(row);
        }
        else
        {
            db.Entry(row).Property(x => x.Version).OriginalValue = form.Version;
        }

        Fill(model, row, form);
        await SaveNamedAsync(cancel);
        await StaleAsync(workspace, cancel);
        return row.Id;
    }

    /// <summary>The sum, the count or the like of a column: the measure that is there already, or a new one with the first name nobody has.</summary>
    /// <param name="column">Null counts the rows of the table.</param>
    /// <param name="names">In the order they are wanted.</param>
    public async Task<MeasureView> BasicMeasureAsync(Person person, long workspace, MeasureKind kind, long? table, long? column, IReadOnlyList<string> names, CancellationToken cancel = default)
    {
        var (there, form) = Basic(await EditAsync(person, workspace, cancel), kind, table, column, names, []);
        return there ?? await OpenMeasureAsync(person, workspace, await SaveMeasureAsync(person, workspace, 0, form!, cancel), cancel);
    }

    /// <summary>The measure that is there already, or the form a new one would be saved with.</summary>
    /// <param name="taken">Names that are given to others in the same moment.</param>
    internal static (MeasureView? There, MeasureForm? Form) Basic(ModelSnapshot model, MeasureKind kind, long? table, long? column, IReadOnlyList<string> names, IReadOnlyCollection<string> taken)
    {
        ArgumentNullException.ThrowIfNull(names);
        if (kind is MeasureKind.Ratio or MeasureKind.Formula || !Enum.IsDefined(kind) || column is { } wanted && !(model.Columns.TryGetValue(wanted, out var found) && model.IsOpen(found)))
        {
            throw new RuleException("Query.Unknown");
        }

        var all = model.Measures.Values.Select(x => View(model, x)).ToList();
        if (all.Find(x => x.Kind == kind && x.ColumnId == column && (column != null || x.TableId == table) && model.IsOpen(model.Measures[x.Id])) is { } there)
        {
            return (there, null);
        }

        var name = names.Concat(Enumerable.Range(2, all.Count + taken.Count + 1).Select(x => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{names[^1]} {x}")))
            .First(x => !all.Select(y => y.Name).Concat(taken).Contains(x, StringComparer.OrdinalIgnoreCase));
        var whole = kind is MeasureKind.Count or MeasureKind.DistinctCount || kind != MeasureKind.Average && column is { } one && model.Columns[one].Type == ColumnType.Whole;
        return (null, new MeasureForm(name, null, kind, column is null ? table : null, column, null, null, null, NumberFormat.Plain, whole ? 0 : 2, null, 0));
    }

    /// <summary>Checks the formula of a measure without saving it, and gives it back with the names of today. It may only use what a catalog shows, so no hidden column.</summary>
    internal async Task<string> ReadFormulaAsync(Person person, long workspace, long id, long? table, string? formula, CancellationToken cancel)
    {
        var model = await EditAsync(person, workspace, cancel);
        var row = new Measure { Id = id, WorkspaceId = workspace };
        Fill(model, row, new MeasureForm("x", null, MeasureKind.Formula, table, null, null, null, formula, NumberFormat.Plain, 2, null, 0));
        foreach (var (column, number) in Formula.References(row.Formula))
        {
            if (column ? !model.IsOpen(model.Columns[number]) : !model.IsOpen(model.Measures[number]))
            {
                throw new RuleException("Formula.Gone", "Formula");
            }
        }

        return Show(model, row.Formula, table)!;
    }

    public async Task DeleteMeasureAsync(Person person, long workspace, long id, CancellationToken cancel = default)
    {
        var model = await EditAsync(person, workspace, cancel);
        var measure = model.Measures.GetValueOrDefault(id) ?? throw new NotFoundException();
        if ((model.UserOf(measure) ?? await Dashboards.DashboardService.UserOfAsync(db, workspace, [], [id], cancel)) is { } user)
        {
            throw new RuleException("Rule.InUse", null, user);
        }

        await db.Measures.Where(x => x.Id == id).ExecuteDeleteAsync(cancel);
    }

    /// <summary>A column that is calculated from the others of its row, or a new one with <paramref name="id"/> 0.</summary>
    public async Task<long> SaveColumnAsync(Person person, long workspace, long table, long id, FormulaColumnForm form, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(form);
        var model = await EditAsync(person, workspace, cancel);
        var row = await db.DataTables.Include(x => x.Columns).SingleOrDefaultAsync(x => x.WorkspaceId == workspace && x.Id == table, cancel) ?? throw new NotFoundException();
        var column = id == 0 ? null : row.Columns.SingleOrDefault(x => x.Id == id && x.Formula is not null) ?? throw new NotFoundException();
        var name = TableService.ReadColumnName(form.Name, row, column);
        var tree = Formula.Read(form.Formula, false, (from, wanted, _) => ColumnOf(model, model.Tables[table], from, wanted, true));
        if (Reaches(model, tree.Root, id))
        {
            throw new RuleException("Formula.Circle", "Formula", name);
        }

        var type = new FormulaSql(model, new Arguments()).Row(tree.Root, table, "f").Type;
        if (column is null)
        {
            if (row.Columns.Count >= Limits.Columns)
            {
                throw new RuleException("Rule.TooManyColumns", null, Limits.Columns);
            }

            // it has a number like every other column, but no place in the physical table
            column = new DataColumn { DataTableId = table, TypeFixed = true, Number = row.Columns.Select(x => x.Number).DefaultIfEmpty().Max() + 1, Position = row.Columns.Select(x => x.Position).DefaultIfEmpty().Max() + 1 };
            row.Columns.Add(column);
        }
        else
        {
            db.Entry(column).Property(x => x.Version).OriginalValue = form.Version;
            db.Entry(column).Property(x => x.Name).IsModified = true;
        }

        (column.Name, column.Formula, column.Type, column.Hidden) = (name, tree.Stored, type == ColumnType.Whole ? ColumnType.Decimal : type, form.Hidden);
        await db.SaveAsync(cancel);
        await StaleAsync(workspace, cancel);
        return column.Id;
    }

    /// <summary>A formula as people read it, with the names of today.</summary>
    internal static string? Show(ModelSnapshot model, string? stored, long? table) => stored is null ? null : Formula.Show(stored, (column, id) => column
        ? model.Columns.TryGetValue(id, out var found) ? found.DataTableId == table ? $"[{found.Name}]" : $"[{model.TableOf(found).Name}].[{found.Name}]" : "[?]"
        : model.Measures.TryGetValue(id, out var measure) ? $"[{measure.Name}]" : "[?]");

    /// <summary>Fills a measure from a form and checks it by building the statement it leads to.</summary>
    internal static void Fill(ModelSnapshot model, Measure row, MeasureForm form)
    {
        row.Name = AccountService.ReadName(form.Name, most: Limits.Name);
        row.Name = row.Name.AsSpan().IndexOfAny('[', ']') >= 0 ? throw new RuleException("Rule.ColumnBrackets", "Name") : row.Name;
        row.Description = AccountService.ReadText(form.Description, "Description", Limits.Description);
        row.Kind = Enum.IsDefined(form.Kind) ? form.Kind : throw new RuleException("Rule.Choose", "Kind");
        row.Format = Enum.IsDefined(form.Format) ? form.Format : throw new RuleException("Rule.Choose", "Format");
        row.Decimals = form.Kind is MeasureKind.Count or MeasureKind.DistinctCount ? 0 : form.Decimals is >= 0 and <= 6 ? form.Decimals : throw new RuleException("Rule.Between", "Decimals", 0, 6);
        row.ForAi = form.ForAi;
        row.Currency = row.Format == NumberFormat.Currency ? AccountService.ReadText(form.Currency, "Currency", 5) : null;
        (row.DataTableId, row.ColumnId, row.NumeratorId, row.DenominatorId, row.Formula) = (null, null, null, null, null);
        var table = form.TableId is { } asked ? model.Tables.GetValueOrDefault(asked) ?? throw new RuleException("Rule.Choose", "TableId") : null;
        switch (row.Kind)
        {
            case MeasureKind.Ratio:
                row.NumeratorId = Part(form.NumeratorId, "NumeratorId");
                row.DenominatorId = Part(form.DenominatorId, "DenominatorId");
                break;
            case MeasureKind.Formula:
                row.DataTableId = table?.Id;
                row.Formula = Formula.Read(form.Formula, true, (from, name, column) => column ? ColumnOf(model, table, from, name, false)
                    : model.Measures.Values.FirstOrDefault(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase))?.Id).Stored;
                break;
            case MeasureKind.Count when form.ColumnId is null:
                row.DataTableId = table?.Id ?? throw new RuleException("Rule.Choose", "ColumnId");
                break;
            default:
                var column = form.ColumnId is { } id ? model.Columns.GetValueOrDefault(id) : null;
                row.ColumnId = column?.Id ?? throw new RuleException("Rule.Choose", "ColumnId");
                row.DataTableId = column.DataTableId;
                break;
        }

        // with the measure as it will be: circles, types and tables show up now and not in the first chart
        var after = new ModelSnapshot
        {
            Workspace = model.Workspace, Tables = model.Tables, Columns = model.Columns, Relationships = model.Relationships, Restricted = model.Restricted, RuleColumns = model.RuleColumns, Mine = null,
            Measures = model.Measures.Values.Where(x => x.Id != row.Id).Append(row).ToDictionary(x => x.Id),
        };
        try
        {
            _ = new QueryBuilder(after, new DataQuery { Measures = [row.Id] }, default).Types();
        }
        catch (RuleException ex) when (row.Kind != MeasureKind.Formula)
        {
            throw new RuleException(ex.Key, row.Kind == MeasureKind.Ratio ? "DenominatorId" : "ColumnId", [.. ex.Values]);
        }

        long Part(long? id, string field) => id is { } part && part != row.Id && model.Measures.ContainsKey(part) ? part : throw new RuleException("Rule.Choose", field);
    }

    internal static MeasureView View(ModelSnapshot model, Measure x)
    {
        var table = x.DataTableId is { } id && model.Tables.TryGetValue(id, out var found) ? found.Name : string.Join(", ", model.TablesOf(x).Select(y => model.Tables[y].Name).Order(StringComparer.CurrentCultureIgnoreCase));
        return new MeasureView(x.Id, x.Name, x.Description, x.Kind, x.DataTableId, table, x.ColumnId, model.SeesAll && x.ColumnId is { } column && model.Columns.TryGetValue(column, out var of) ? of.Name : null,
            x.NumeratorId, x.DenominatorId, model.SeesAll ? Show(model, x.Formula, x.DataTableId) : null, x.Format, x.Decimals, x.Currency, x.Version, x.ForAi);
    }

    /// <summary>The number of a column by its name. A name without a table is looked up in the table of the measure, else it has to be the only one.</summary>
    internal static long? ColumnOf(ModelSnapshot model, DataTable? table, string? from, string name, bool onlyThis)
    {
        var tables = from is null ? table is null ? model.Tables.Values : [table] : model.Tables.Values.Where(x => x.Name.Equals(from, StringComparison.OrdinalIgnoreCase));
        var found = tables.Where(x => !onlyThis || x == table).SelectMany(x => x.Columns).Where(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).Take(2).ToList();
        return found is [var one] ? one.Id : null;
    }

    internal async Task<ModelSnapshot> EditAsync(Person person, long workspace, CancellationToken cancel) =>
        await ModelSnapshot.LoadAsync(db, workspace, person, (await workspaces.OpenAsync(person, workspace, WorkspaceLevel.Edit, cancel)).Level, cancel);

    /// <summary>The model has changed, so every calculated table is calculated again.</summary>
    private Task StaleAsync(long workspace, CancellationToken cancel) =>
        db.DataTables.Where(x => x.WorkspaceId == workspace && x.Kind == TableKind.Calculated).ExecuteUpdateAsync(x => x.SetProperty(y => y.Stale, true), cancel);

    /// <summary>Without the relationship the rights of one table would no longer reach the other. Only somebody who manages the workspace may do that.</summary>
    private async Task KeepRightsAsync(Person person, long workspace, ModelSnapshot model, Relationship edge, CancellationToken cancel)
    {
        if (model.RulesReaching(edge.FromTableId).Count > 0 || model.RulesReaching(edge.ToTableId).Count > 0)
        {
            await workspaces.OpenAsync(person, workspace, WorkspaceLevel.Manage, cancel);
        }
    }

    private static bool Reaches(ModelSnapshot model, FormulaNode node, long id) => id != 0 && node switch
    {
        ColumnNode x => x.Id == id || model.Columns[x.Id].Formula is { } inner && Reaches(model, Formula.Open(inner, false), id),
        MinusNode x => Reaches(model, x.Inner, id),
        NotNode x => Reaches(model, x.Inner, id),
        BinaryNode x => Reaches(model, x.Left, id) || Reaches(model, x.Right, id),
        CallNode x => x.Arguments.Any(y => Reaches(model, y, id)),
        _ => false,
    };

    private async Task SaveNamedAsync(CancellationToken cancel)
    {
        try
        {
            await db.SaveAsync(cancel);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            throw new RuleException("Rule.MeasureName", "Name");
        }
    }
}
