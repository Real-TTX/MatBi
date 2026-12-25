using System.Text.RegularExpressions;

namespace MatBi.Tests.Structure;

/// <summary>Pages and endpoints reach the database only through the services.</summary>
public sealed partial class LayerTests
{
    [Fact]
    public void There_is_no_database_in_the_web_project()
    {
        var found = Repository.Files("src/MatBi.Web", ".cs", ".cshtml").SelectMany(file => Database().Matches(file.Text).Select(match => $"{file.At(match.Index)}: {match.Value}"));
        Repository.Clean(found);
    }

    [Fact]
    public void Core_depends_on_nothing() =>
        Assert.DoesNotMatch("<(PackageReference|ProjectReference|FrameworkReference)", Assert.Single(Repository.Files("src/MatBi.Core", ".csproj")).Text);

    [Fact]
    public void Nothing_comes_from_a_foreign_server()
    {
        var found = Repository.Files("src/MatBi.Web", ".cshtml").SelectMany(page => Razor.Tags(page.Text)
            .Where(tag => tag.Name is "script" or "link" or "img" && tag.Attributes.Any(x => x.Key is "src" or "href" && x.Value.Contains("//", StringComparison.Ordinal)))
            .Select(tag => page.At(tag.Start)));
        Repository.Clean(found);
    }

    [GeneratedRegex(@"\b(MatBiDbContext|DbContext|DbSet|EntityFrameworkCore|Npgsql|Dapper|FromSql|ExecuteSql|SqlQuery)\b")]
    private static partial Regex Database();
}
