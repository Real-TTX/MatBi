using MatBi.Core.Enums;

namespace MatBi.Core.Common;

/// <summary>Every persisted row carries creation/update audit fields.</summary>
public interface IAuditableEntity
{
    long Id { get; set; }
    DateTime CreateDate { get; set; }
    long CreateUserId { get; set; }
    DateTime UpdateDate { get; set; }
    long UpdateUserId { get; set; }
}

/// <summary>Rows that support soft delete via <see cref="UpdateState"/>.</summary>
public interface ISoftDeletableEntity : IAuditableEntity
{
    UpdateState UpdateState { get; set; }
}

public abstract class AuditableEntity : IAuditableEntity
{
    public long Id { get; set; }
    public DateTime CreateDate { get; set; }
    public long CreateUserId { get; set; }
    public DateTime UpdateDate { get; set; }
    public long UpdateUserId { get; set; }
}

public abstract class SoftDeletableEntity : AuditableEntity, ISoftDeletableEntity
{
    public UpdateState UpdateState { get; set; } = UpdateState.Created;
}
