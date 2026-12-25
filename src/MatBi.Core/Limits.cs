namespace MatBi.Core;

/// <summary>How long a value may be. The forms, the services and the database use the same numbers.</summary>
public static class Limits
{
    public const int Email = 254;
    public const int PersonName = 100;
    public const int Name = 100;
    public const int Description = 500;
    public const int Password = 200;
    public const int MinPassword = 10;
    public const int UserAgent = 300;
    public const int ColumnName = 200;

    /// <summary>What one table can hold in columns. PostgreSQL ends at 1600.</summary>
    public const int Columns = 1000;

    /// <summary>The largest file somebody may upload.</summary>
    public const long Upload = 500L * 1024 * 1024;

    /// <summary>The most that is loaded from a web address.</summary>
    public const long Download = 200L * 1024 * 1024;

    /// <summary>The largest answer another Mat app may give at once.</summary>
    public const long AppPage = 32L * 1024 * 1024;
}
