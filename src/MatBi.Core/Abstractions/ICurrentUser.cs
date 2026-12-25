namespace MatBi.Core.Abstractions;

/// <summary>Ambient current user, used e.g. by the audit interceptor. Null when unauthenticated (system context).</summary>
public interface ICurrentUser
{
    long? UserId { get; }
}
