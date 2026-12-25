using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace MatBi.Infrastructure.Data;

/// <summary>Brings the database up to date at the start and says whether it answers.</summary>
public sealed class DatabaseStarter(MatBiDbContext db, ILogger<DatabaseStarter> log)
{
    /// <summary>Applies the migrations. In a stack the database may come up later than the app, so it tries for a minute.</summary>
    public async Task StartAsync(CancellationToken cancel = default)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await db.Database.MigrateAsync(cancel);
                return;
            }
            catch (Exception ex) when (attempt < 20 && ex is NpgsqlException and not PostgresException { SqlState: "28P01" or "42501" })
            {
                log.LogWarning("The database does not answer yet, try {Attempt}: {Message}", attempt, ex.Message);
                await Task.Delay(TimeSpan.FromSeconds(3), cancel);
            }
        }
    }

    public Task<bool> IsAnsweringAsync(CancellationToken cancel = default) => db.Database.CanConnectAsync(cancel);
}
