using System.Data;
using System.Data.Common;
using MatBi.Core;
using MatBi.Core.Data;
using Microsoft.Data.SqlClient;
using MySqlConnector;
using Npgsql;

namespace MatBi.Infrastructure.Loading;

/// <summary>
/// A table or a query of another database. MatBi only reads: PostgreSQL and MySQL get a read-only transaction. SQL Server has none, so what a query changes there is
/// taken back. The account MatBi uses should still have no more rights than reading.
/// </summary>
internal sealed class DatabaseRows(SourceKind kind, SourceSettings settings, string? secret, ReadSettings read) : RowSource
{
    private const int ConnectSeconds = 15;
    private const int CommandSeconds = 1800;

    public override async Task<RowReader> OpenAsync(CancellationToken cancel)
    {
        var (sql, above) = Sql();
        return await OpenAsync(sql, above, cancel);
    }

    /// <summary>Tables and views as <c>schema.name</c>. Answers only when address and sign-in are right.</summary>
    public async Task<IReadOnlyList<string>> TablesAsync(CancellationToken cancel)
    {
        const string Columns = "select table_schema, table_name from information_schema.tables where ";
        await using var reader = await OpenAsync(kind switch
        {
            SourceKind.Postgres => Columns + "table_schema not in ('pg_catalog', 'information_schema') order by 1, 2",
            SourceKind.MySql => Columns + "table_schema = database() order by 1, 2",
            _ => "select s.name, o.name from sys.objects o join sys.schemas s on s.schema_id = o.schema_id where o.type in ('U', 'V') and o.is_ms_shipped = 0 order by 1, 2",
        }, null, cancel);
        var names = new List<string>();
        while (names.Count < 5000 && await reader.NextAsync(cancel))
        {
            names.Add($"{Values.Text(reader.Value(0)!)}.{Values.Text(reader.Value(1)!)}");
        }

        return names;
    }

    private (string Sql, object? Above) Sql()
    {
        if (!string.IsNullOrWhiteSpace(read.Query))
        {
            return (read.Query.Trim().TrimEnd(';'), null);
        }

        if (string.IsNullOrWhiteSpace(read.Table))
        {
            throw new RuleException("Load.NoTable");
        }

        var sql = $"select * from {string.Join('.', read.Table.Split('.', 2).Select(Quote))}";
        // a margin of a day: the server may count in another time zone. The loader looks at every row again.
        object? above = Above?.Value switch
        {
            DateOnly day when day > DateOnly.MinValue => day.AddDays(-1).ToDateTime(TimeOnly.MinValue),
            DateTime moment when moment.Year > 1 => moment.AddDays(-1),
            long or decimal => Above.Value.Value,
            _ => null,
        };
        return above is null ? (sql, null) : ($"{sql} where {Quote(Above!.Value.Column)} > @above", above);
    }

    private string Quote(string name) => kind switch
    {
        SourceKind.Postgres => $"\"{name.Replace("\"", "\"\"")}\"",
        SourceKind.MySql => $"`{name.Replace("`", "``")}`",
        _ => $"[{name.Replace("]", "]]")}]",
    };

    private async Task<RowReader> OpenAsync(string sql, object? above, CancellationToken cancel)
    {
        var connection = Connection();
        DbTransaction? transaction = null;
        DbCommand? command = null;
        try
        {
            await connection.OpenAsync(cancel);
            if (connection is MySqlConnection)
            {
                await using var only = connection.CreateCommand();
                only.CommandText = "set session transaction read only";
                await only.ExecuteNonQueryAsync(cancel);
            }

            transaction = connection is MySqlConnection mysql
                ? await mysql.BeginTransactionAsync(IsolationLevel.RepeatableRead, true, cancel)
                : await connection.BeginTransactionAsync(kind == SourceKind.Postgres ? IsolationLevel.RepeatableRead : IsolationLevel.ReadCommitted, cancel);
            if (connection is NpgsqlConnection postgres)
            {
                await using (var only = new NpgsqlCommand("set transaction read only", postgres))
                {
                    await only.ExecuteNonQueryAsync(cancel);
                }

                // a batch takes exactly one statement per entry, so a query cannot end the read-only transaction and go on
                var batch = new NpgsqlBatch(postgres) { Timeout = CommandSeconds };
                var entry = new NpgsqlBatchCommand(above is null ? sql : sql.Replace("@above", "$1", StringComparison.Ordinal));
                if (above is not null)
                {
                    entry.Parameters.Add(new NpgsqlParameter { Value = above });
                }

                batch.BatchCommands.Add(entry);
                return new Reader(await batch.ExecuteReaderAsync(cancel), connection, transaction, batch);
            }

            command = connection.CreateCommand();
            (command.CommandText, command.CommandTimeout, command.Transaction) = (sql, CommandSeconds, transaction);
            if (above is not null)
            {
                var parameter = command.CreateParameter();
                (parameter.ParameterName, parameter.Value) = ("@above", above);
                command.Parameters.Add(parameter);
            }

            return new Reader(await command.ExecuteReaderAsync(cancel), connection, transaction, command);
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    private DbConnection Connection()
    {
        var host = settings.Host ?? "";
        return kind switch
        {
            SourceKind.Postgres => new NpgsqlConnection(new NpgsqlConnectionStringBuilder
            {
                Host = host,
                Port = settings.Port ?? 5432,
                Database = settings.Database,
                Username = settings.User,
                Password = secret,
                SslMode = !settings.Encrypt ? SslMode.Prefer : settings.TrustCertificate ? SslMode.Require : SslMode.VerifyFull,
                Timeout = ConnectSeconds,
                CommandTimeout = CommandSeconds,
                Pooling = false,
                ApplicationName = "MatBi",
            }.ConnectionString),
            SourceKind.MySql => new MySqlConnection(new MySqlConnectionStringBuilder
            {
                Server = host,
                Port = (uint)(settings.Port ?? 3306),
                Database = settings.Database ?? "",
                UserID = settings.User ?? "",
                Password = secret ?? "",
                SslMode = !settings.Encrypt ? MySqlSslMode.Preferred : settings.TrustCertificate ? MySqlSslMode.Required : MySqlSslMode.VerifyFull,
                ConnectionTimeout = ConnectSeconds,
                DefaultCommandTimeout = CommandSeconds,
                Pooling = false,
                ApplicationName = "MatBi",
            }.ConnectionString),
            SourceKind.SqlServer => new SqlConnection(new SqlConnectionStringBuilder
            {
                DataSource = settings.Port is { } port ? $"{host},{port}" : host,
                InitialCatalog = settings.Database ?? "",
                UserID = settings.User ?? "",
                Password = secret ?? "",
                Encrypt = settings.Encrypt ? SqlConnectionEncryptOption.Mandatory : SqlConnectionEncryptOption.Optional,
                TrustServerCertificate = settings.TrustCertificate,
                ApplicationIntent = ApplicationIntent.ReadOnly,
                ConnectTimeout = ConnectSeconds,
                Pooling = false,
                ApplicationName = "MatBi",
            }.ConnectionString),
            _ => throw new RuleException("Load.Kind"),
        };
    }

    private sealed class Reader(DbDataReader reader, DbConnection connection, DbTransaction transaction, IAsyncDisposable command) : QueryReader(reader)
    {
        public override async ValueTask DisposeAsync()
        {
            try
            {
                await base.DisposeAsync();
                await command.DisposeAsync();
                await transaction.RollbackAsync(CancellationToken.None);
            }
            catch (Exception ex) when (ex is DbException or InvalidOperationException or IOException or OperationCanceledException)
            {
                // the connection is broken or was cancelled, there is nothing left to take back
            }

            await connection.DisposeAsync();
        }
    }
}
