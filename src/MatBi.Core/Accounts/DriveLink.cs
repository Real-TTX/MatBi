using MatBi.Core.Common;

namespace MatBi.Core.Accounts;

/// <summary>The MatDrive of a person: one per account. MatBi reads and writes there with the rights of that person and nobody else's.</summary>
public class DriveLink : AuditableEntity
{
    public long AccountId { get; set; }
    public Account? Account { get; set; }
    public string Address { get; set; } = string.Empty;

    /// <summary>The account over there: its address signs in, its name is for people.</summary>
    public string Email { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;

    /// <summary>The app password MatDrive made for MatBi, encrypted.</summary>
    public string ProtectedSecret { get; set; } = string.Empty;
}
