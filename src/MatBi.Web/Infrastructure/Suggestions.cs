namespace MatBi.Web.Infrastructure;

/// <summary>What the AI proposes for a list. The value goes back with the form and is checked there like any other input.</summary>
/// <param name="Page">The address of the list.</param>
public sealed record Suggestions(string Page, IReadOnlyList<Suggestion> Lines);

public sealed record Suggestion(string Value, string Label, string Sub);
