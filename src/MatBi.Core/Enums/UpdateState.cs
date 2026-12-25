namespace MatBi.Core.Enums;

/// <summary>Soft-delete lifecycle state stored on <c>UpdateState</c> columns.</summary>
public enum UpdateState
{
    Deleted = 0,
    Created = 1,
    Updated = 2
}
