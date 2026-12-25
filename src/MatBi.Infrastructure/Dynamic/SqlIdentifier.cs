namespace MatBi.Infrastructure.Dynamic;

/// <summary>Safe quoting of Postgres identifiers — the only defense at the one place runtime DDL is unavoidable.</summary>
public static class SqlIdentifier
{
    public static string Quote(string identifier)
    {
        if (string.IsNullOrEmpty(identifier))
            throw new ArgumentException("Identifier must not be empty.", nameof(identifier));
        if (identifier.Contains('\0'))
            throw new ArgumentException("Identifier contains an invalid character.", nameof(identifier));

        return "\"" + identifier.Replace("\"", "\"\"") + "\"";
    }

    /// <summary>Quotes a table in the obj schema: obj."name".</summary>
    public static string ObjTable(string table) => "obj." + Quote(table);
}
