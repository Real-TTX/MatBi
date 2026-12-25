namespace MatBi.Core.Dashboards;

/// <summary>The columns and measures of a dashboard. Whoever has nothing but the dashboard can use these and learns of no others.</summary>
public sealed record DashboardOffer(HashSet<long> Columns, HashSet<long> Measures)
{
    public static DashboardOffer Of(params IEnumerable<DashboardDocument> documents) => new(documents.SelectMany(x => x.Columns()).ToHashSet(), documents.SelectMany(x => x.Measures()).ToHashSet());

    public DashboardOffer With(DashboardOffer other) => new(Columns.Union(other.Columns).ToHashSet(), Measures.Union(other.Measures).ToHashSet());

    /// <summary>Whether the document needs nothing else.</summary>
    public bool Holds(DashboardDocument document) => document.Columns().All(Columns.Contains) && document.Measures().All(Measures.Contains);
}
