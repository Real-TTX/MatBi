using MatBi.Core.Rights;

namespace MatBi.Core.Accounts;

/// <summary>Who is asking. Every service method takes one and checks its rights itself.</summary>
public sealed record Person(long Id, string Name, string Email, string Language, AppRole Role)
{
    public bool Can(Right right) => Role.Has(right);

    /// <exception cref="ForbiddenException">The role does not allow it.</exception>
    public void Demand(Right right)
    {
        if (!Can(right))
        {
            throw new ForbiddenException();
        }
    }
}

/// <summary>From where a request comes, for the list of signed-in devices.</summary>
public sealed record ClientInfo(string? IpAddress, string? UserAgent);

/// <summary>The session of a request. While <see cref="NeedsCode"/> is set, it reaches nothing but the page for the code.</summary>
public sealed record Session(long Id, bool NeedsCode, bool Persistent, Person Person)
{
    /// <exception cref="ForbiddenException">The second factor is still missing.</exception>
    public void DemandOpen()
    {
        if (NeedsCode)
        {
            throw new ForbiddenException();
        }
    }
}
