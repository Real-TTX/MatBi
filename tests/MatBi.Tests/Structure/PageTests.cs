using System.Reflection;
using System.Text.RegularExpressions;
using MatBi.Web.Infrastructure;

namespace MatBi.Tests.Structure;

/// <summary>What holds for every page, whoever writes it.</summary>
public sealed partial class PageTests
{
    private static readonly IReadOnlyList<Source> Pages = Repository.Files("src/MatBi.Web", ".cshtml");

    [Fact]
    public void Every_page_says_once_who_may_open_it_and_that_fits_to_its_address()
    {
        var wrong = new List<string>();
        foreach (var (file, address, model) in Portal.Pages)
        {
            var access = model.GetCustomAttributes<AccessAttribute>().Select(attribute => attribute.GetType()).ToList();
            var fits = access switch
            {
                [var one] when one == typeof(NeedsLevelAttribute) => Lies("/w/{workspace}") && !Lies("/w/{workspace}/dashboards/{line}"),
                [var one] when one == typeof(NeedsDashboardAttribute) => Lies("/w/{workspace}/dashboards/{line}"),
                [var one] when one == typeof(NeedsLinkAttribute) => Lies("/s"),
                [var one] when one == typeof(NeedsAttribute) => Lies("/admin") || address == "/workspaces/new",
                [_] => !Lies("/admin") && !Lies("/w") && !Lies("/s"),
                _ => false,
            };
            if (!fits)
            {
                wrong.Add($"{file} ({address}): {(access.Count == 0 ? "nothing" : string.Join(", ", access.Select(type => type.Name)))}");
            }

            bool Lies(string area) => address == area || address.StartsWith(area + "/", StringComparison.Ordinal);
        }

        Assert.Equal(Pages.Count(page => Razor.WithoutComments(page.Text).TrimStart().StartsWith("@page", StringComparison.Ordinal)), Portal.Pages.Count);
        Repository.Clean(wrong);
    }

    [Fact]
    public void No_page_brings_a_script_or_a_style_of_its_own()
    {
        // the content policy forbids them, so they would not even work
        var wrong = new List<string>();
        foreach (var page in Pages)
        {
            foreach (var tag in Razor.Tags(page.Text).Where(tag => !tag.Closes))
            {
                if (tag.Name == "style" || (tag.Name == "script" && !tag.Attributes.ContainsKey("src")))
                {
                    wrong.Add($"{page.At(tag.Start)}: <{tag.Name}>");
                }

                wrong.AddRange(tag.Attributes.Keys.Where(name => name.Equals("style", StringComparison.OrdinalIgnoreCase) || Handler().IsMatch(name)).Select(name => $"{page.At(tag.Start)}: <{tag.Name} {name}=>"));
            }
        }

        Repository.Clean(wrong);
    }

    [Fact]
    public void Every_form_that_sends_something_carries_its_token()
    {
        // Razor puts the hidden field into every form that posts, but not into one with an address of its own
        Assert.Contains("@addTagHelper *, Microsoft.AspNetCore.Mvc.TagHelpers", Pages.Single(page => page.Path.EndsWith("/Pages/_ViewImports.cshtml", StringComparison.Ordinal)).Text, StringComparison.Ordinal);
        var (forms, wrong) = (0, new List<string>());
        foreach (var page in Pages)
        {
            foreach (var form in Razor.Tags(page.Text).Where(tag => tag is { Name: "form", Closes: false }))
            {
                forms++;
                var posts = form.Attributes.GetValueOrDefault("method", "get").Equals("post", StringComparison.OrdinalIgnoreCase);
                var own = form.Attributes.Keys.Any(name => name.Equals("action", StringComparison.OrdinalIgnoreCase));
                var token = form.Attributes.GetValueOrDefault("asp-antiforgery");
                var guided = form.Attributes.Keys.Any(name => name.StartsWith("asp-", StringComparison.OrdinalIgnoreCase));
                if (token == "false" || (posts && own && token != "true") || (!posts && guided))
                {
                    wrong.Add($"{page.At(form.Start)}: {(posts ? "no asp-antiforgery=\"true\"" : "no method=\"post\"")}");
                }
            }
        }

        Assert.True(forms > 0);
        Repository.Clean(wrong);

        // and nobody switches the check off, only the page of the errors, which can be asked for with every method, and the password of a link: in a frame of another site there is no cookie to compare with
        var open = typeof(SessionCookie).Assembly.GetTypes().Where(type => type.GetCustomAttributes().Any(attribute => attribute.GetType().Name.StartsWith("IgnoreAntiforgeryToken", StringComparison.Ordinal)));
        Assert.Equal(["MatBi.Web.Pages.ErrorModel", "MatBi.Web.Pages.Links.IndexModel"], open.Select(type => type.FullName).Order());
    }

    [Fact]
    public void Every_cell_of_a_table_has_a_label_for_the_phone()
    {
        var (cells, wrong) = (0, new List<string>());
        foreach (var page in Pages)
        {
            // a part of a page may bring only the rows; only a table that is none of the toolkit is left alone
            var other = false;
            foreach (var tag in Razor.Tags(page.Text))
            {
                if (tag.Name == "table")
                {
                    other = !tag.Closes && !tag.HasClass("mat-table");
                }
                else if (tag is { Name: "td", Closes: false } && !other)
                {
                    cells++;
                    if (!tag.HasClass("mat-table__cell-actions") && string.IsNullOrWhiteSpace(tag.Attributes.GetValueOrDefault("data-label")))
                    {
                        wrong.Add(page.At(tag.Start));
                    }
                }
            }
        }

        Assert.True(cells > 0);
        Repository.Clean(wrong);
    }

    [GeneratedRegex("^on[a-z]+$", RegexOptions.IgnoreCase)]
    private static partial Regex Handler();
}
