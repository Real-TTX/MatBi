namespace MatBi.Core.Accounts;

/// <summary>Which person of MatAi an account of MatBi is, for those whom MatIdentity does not name in both. One per account.</summary>
public class ToolLink
{
    public long AccountId { get; set; }
    public Account? Account { get; set; }

    /// <summary>The connection with MatAi and the number of the person over there. A new key of the connection is another connection.</summary>
    public string? Person { get; set; }
    public DateTime? Since { get; set; }

    /// <summary>The code the person tells MatAi once, as a hash.</summary>
    public string? CodeHash { get; set; }
    public DateTime? CodeUntil { get; set; }
}
