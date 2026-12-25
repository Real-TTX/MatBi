using MatBi.Core.Rights;
using MatBi.Infrastructure.Alarms;
using MatBi.Web.Infrastructure;

namespace MatBi.Web.Pages.Workspace.Alarms;

/// <summary>What is watched: everything for those who edit, for the others what they are told about.</summary>
[NeedsLevel(WorkspaceLevel.View)]
public sealed class IndexModel(AlarmService alarms) : WorkspacePage
{
    public ListView<AlarmView> List { get; private set; } = null!;

    public bool MayEdit => Workspace.Level >= WorkspaceLevel.Edit;

    public bool CanTell { get; private set; }

    public async Task OnGetAsync()
    {
        List = new ListView<AlarmView>(Request, await alarms.ListAsync(Person, Workspace.Id, Ct), x => x.Name, x => x.Measure?.Name, (T("Alarm.One"), T("Alarm.Many"), T("Alarm.Search")));
        CanTell = await alarms.CanTellAsync(Ct);
    }
}
