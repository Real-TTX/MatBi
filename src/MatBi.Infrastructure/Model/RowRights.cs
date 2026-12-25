using MatBi.Core;
using MatBi.Core.Data;
using MatBi.Core.Model;
using MatBi.Infrastructure.Loading;

namespace MatBi.Infrastructure.Model;

/// <summary>
/// The condition a row has to meet so that the person may see it. The rules of every table that hangs together with this one count, whichever way the relationships run and however far away
/// it is: a sale is only seen with its region, a region only with a sale somebody may see. A calendar passes nothing on.
/// </summary>
internal sealed class RowRights(ModelSnapshot model, FormulaSql formulas, Arguments arguments)
{
    /// <summary>More conditions than this are refused, and with them the answer.</summary>
    private const int Most = 300;
    private int _aliases;

    /// <returns>Null when every row is open.</returns>
    /// <exception cref="RuleException">A rule cannot be applied. Then there is no answer at all.</exception>
    public string? Condition(DataTable table, string alias) => model.SeesAll || model.RulesReaching(table.Id).Count == 0 ? null : Visible(table, alias, null, [table.Id]);

    private string? Visible(DataTable table, string alias, Relationship? cameFrom, HashSet<long> seen)
    {
        var conditions = new List<string>();
        if (model.Restricted.Contains(table.Id))
        {
            conditions.Add("(" + string.Join(" or ", model.Mine!.Where(x => x.DataTableId == table.Id).Select(x => Matches(x, alias)).DefaultIfEmpty("false")) + ")");
        }

        foreach (var edge in table.Kind == TableKind.Calendar ? [] : model.Relationships.Where(x => x != cameFrom && (x.FromTableId == table.Id || x.ToTableId == table.Id)))
        {
            var up = edge.FromTableId == table.Id;
            var (other, own, foreign) = up ? (model.Tables[edge.ToTableId], edge.FromColumnId, edge.ToColumnId) : (model.Tables[edge.FromTableId], edge.ToColumnId, edge.FromColumnId);
            if (seen.Contains(other.Id) || model.RulesReaching(other.Id).Count == 0)
            {
                continue;
            }

            if (++_aliases > Most)
            {
                throw new RuleException("Query.Rights");
            }

            var next = "r" + _aliases.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (Visible(other, next, edge, [.. seen, other.Id]) is not { } inner)
            {
                continue; // the rules beyond it are only reached over tables that were seen already
            }

            if (model.Problem(edge) is not null)
            {
                throw new RuleException("Query.Rights");
            }

            conditions.Add(other.Physical is null ? "false" :
                $"exists (select 1 from {TableStore.Table(other.Physical)} {next} where {next}.{TableStore.Column(model.Columns[foreign].Number)} = {alias}.{TableStore.Column(model.Columns[own].Number)} and {inner})");
        }

        return conditions.Count == 0 ? null : string.Join(" and ", conditions);
    }

    private string Matches(RowRule rule, string alias)
    {
        var column = formulas.Column(model.Columns[rule.ColumnId], alias);
        return QueryValues.Read(rule.Values, column.Type, true) is { } values ? $"({column.Sql} = any({arguments.Add(values, QueryValues.ArrayType(column.Type))}))" : "false";
    }
}
