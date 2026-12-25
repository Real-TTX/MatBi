using MatBi.Core.Rights;
using MatBi.Infrastructure.Sources;
using MatBi.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatBi.Web.Pages.Workspace.Sources;

/// <summary>Connects another Mat app: its address, then the approval over there.</summary>
[NeedsLevel(WorkspaceLevel.Edit)]
public sealed class AppModel(AppSourceService apps, DataSourceService sources) : ApprovalPage
{
    /// <summary>The source whose approval is renewed. 0 for a new one.</summary>
    [BindProperty(SupportsGet = true, Name = "renew")]
    public long Renew { get; set; }

    private long Workspace => Visitor.Workspace!.Id;

    public string List => FormattableString.Invariant($"/w/{Workspace}/sources");

    public override string Own => List + "/app" + (Renew == 0 ? "" : FormattableString.Invariant($"?renew={Renew}"));

    public override IReadOnlyList<(string Name, string Value)> Fields => [("Url", Address ?? "")];

    protected override Task<AppRequest> AskAsync() => apps.AskAsync(Person, Workspace, Renew, Address, Request.Host.Host, Ct);

    protected override async Task<(AppApproval State, string Next)> LookAsync()
    {
        var (state, source) = await apps.ConnectAsync(Person, Workspace, Ticket, Ct);
        return (state, FormattableString.Invariant($"{List}/{source}/app"));
    }

    protected override async Task LoadAsync()
    {
        if (Renew != 0 && !Waiting)
        {
            Address = (await sources.OpenAsync(Person, Workspace, Renew, Ct)).Settings.Url;
        }
    }
}
