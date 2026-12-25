namespace MatBi.Core.Reports;

/// <summary>Who a mail goes to. Groups count as the people in them at the moment of sending; people and groups that no longer exist are passed over.</summary>
/// <param name="Addresses">Mail addresses without an account.</param>
public sealed record Audience(IReadOnlyList<long> People, IReadOnlyList<long> Groups, IReadOnlyList<string> Addresses)
{
    public const int MostAddresses = 20;

    public bool IsEmpty => People.Count + Groups.Count + Addresses.Count == 0;
}
