namespace MatBi.Web.Pages.Workspace.Tables;

/// <summary>What <c>_Calendar.cshtml</c> asks for. <c>DE</c> stands for the holidays of all states.</summary>
public interface ICalendarFields
{
    int? FromYear { get; }

    int? ToYear { get; }

    string? State { get; }

    /// <summary>Further states, joined by a comma.</summary>
    string? More { get; }
}
