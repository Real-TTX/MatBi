using MatBi.Core.Common;
using MatBi.Core.Rights;

namespace MatBi.Core.Accounts;

/// <summary>Somebody who can sign in. The e-mail address is the name of the account, unique without regard to case.</summary>
public class Account : AuditableEntity
{
    public string Email { get; set; } = string.Empty;

    /// <summary>The address in lower case, for finding and for the unique index.</summary>
    public string EmailKey { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;
    public AppRole Role { get; set; }
    public string Language { get; set; } = Languages.German;

    /// <summary>Empty for somebody who signs in with MatIdentity only.</summary>
    public string? PasswordHash { get; set; }

    /// <summary>The <c>sub</c> of the linked MatIdentity account.</summary>
    public string? IdentitySubject { get; set; }

    public bool Disabled { get; set; }

    /// <summary>The secret of the authenticator app, encrypted. Set up but not confirmed while <see cref="TwoFactorAt"/> is empty.</summary>
    public string? TwoFactorSecret { get; set; }
    public DateTime? TwoFactorAt { get; set; }

    /// <summary>The time step of the last code, so that a code works once.</summary>
    public long TwoFactorStep { get; set; }

    public int FailedSignIns { get; set; }
    public DateTime? LockedUntil { get; set; }
    public uint Version { get; set; }

    public ICollection<GroupMember> Groups { get; set; } = [];
}

/// <summary>An open session. The cookie holds a random token, the table its hash.</summary>
public class AccountSession
{
    public long Id { get; set; }
    public long AccountId { get; set; }
    public Account? Account { get; set; }
    public byte[] TokenHash { get; set; } = [];
    public DateTime CreateDate { get; set; }
    public DateTime LastSeenAt { get; set; }
    public DateTime ExpiresAt { get; set; }
    public bool Persistent { get; set; }

    /// <summary>The password was right, the code of the authenticator app is missing.</summary>
    public bool NeedsCode { get; set; }
    public string? IpAddress { get; set; }
    public string? UserAgent { get; set; }

    /// <summary>After a sign-in through MatIdentity: its session, so that a sign-out there ends this one.</summary>
    public string? IdentitySessionId { get; set; }

    /// <summary>The ID token, which MatIdentity wants back at the sign-out.</summary>
    public string? IdentityToken { get; set; }
}

/// <summary>A code for the day the authenticator app is gone. Works once.</summary>
public class RecoveryCode
{
    public long Id { get; set; }
    public long AccountId { get; set; }
    public byte[] CodeHash { get; set; } = [];
    public DateTime? UsedAt { get; set; }
}

/// <summary>Somebody asked to join. The link holds a random token, the table its hash.</summary>
public class Invitation : AuditableEntity
{
    public string Email { get; set; } = string.Empty;
    public string EmailKey { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public AppRole Role { get; set; }
    public byte[] TokenHash { get; set; } = [];
    public DateTime ExpiresAt { get; set; }
}

/// <summary>A group of people. Workspaces are shared with groups or single people.</summary>
public class Group : AuditableEntity
{
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public uint Version { get; set; }
    public ICollection<GroupMember> Members { get; set; } = [];
}

public class GroupMember
{
    public long GroupId { get; set; }
    public Group? Group { get; set; }
    public long AccountId { get; set; }
    public Account? Account { get; set; }
}
