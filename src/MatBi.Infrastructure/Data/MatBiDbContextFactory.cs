using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace MatBi.Infrastructure.Data;

/// <summary>
/// Design-time factory so <c>dotnet ef migrations</c> can build the context without booting the web host.
/// Override the connection via the <c>MATBI_DESIGN_CONNECTION</c> environment variable.
/// </summary>
public sealed class MatBiDbContextFactory : IDesignTimeDbContextFactory<MatBiDbContext>
{
    public MatBiDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("MATBI_DESIGN_CONNECTION")
            ?? "Host=localhost;Port=5432;Database=matbi;Username=matbi;Password=matbi";

        var options = new DbContextOptionsBuilder<MatBiDbContext>()
            .UseNpgsql(connectionString)
            .Options;

        return new MatBiDbContext(options);
    }
}
