using MatBi.Core.Accounts;
using MatBi.Infrastructure.Workspaces;

namespace MatBi.Web.Infrastructure;

/// <summary>The base of every page: texts, who is there, and turning a broken rule into a message at its field.</summary>
public abstract class PortalPage : UiPageModel
{
    protected Visitor Visitor => HttpContext.RequestServices.GetRequiredService<Visitor>();

    protected ClientInfo Client => new(HttpContext.Connection.RemoteIpAddress?.ToString(), Request.Headers.UserAgent);

    protected static string T(string key, params object?[] values) => PageTexts.Get(key, values);

    /// <summary>Runs a change. False when a rule was broken or somebody else was faster; then the message stands at the form and the page is shown again.</summary>
    protected async Task<bool> TryAsync(Func<Task> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        if (!ModelState.IsValid)
        {
            return false; // a value that does not exist, sent by hand
        }

        try
        {
            await change();
            return true;
        }
        catch (RuleException ex)
        {
            AddError(ex.Field, T(ex.Key, [.. ex.Values]));
        }
        catch (ConflictException)
        {
            Conflicted = true;
            ModelState.Clear(); // the message promises the new state, so the fields must not keep what was typed
            AddError(null, T("Page.Conflict"));
        }

        return false;
    }

    /// <summary>Somebody else has changed the record: the page loads it anew instead of keeping the input.</summary>
    protected bool Conflicted { get; private set; }

    protected static Pace StartPace() => Pace.Start();
}

/// <summary>A page for somebody who is signed in.</summary>
public abstract class PersonPage : PortalPage
{
    public Session Session => Visitor.Session ?? throw new InvalidOperationException("Nobody is signed in: the access attribute of the page is wrong.");

    public Person Person => Session.Person;
}

/// <summary>A page inside of a workspace.</summary>
public abstract class WorkspacePage : PersonPage
{
    public WorkspaceView Workspace => Visitor.Workspace ?? throw new InvalidOperationException("No workspace is open: the access attribute of the page is wrong.");

    public string Here(string path = "") => $"/w/{Workspace.Id}{path}";
}
