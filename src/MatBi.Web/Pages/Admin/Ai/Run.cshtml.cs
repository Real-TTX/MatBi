using MatBi.Core.Rights;
using MatBi.Infrastructure.Ai;
using MatBi.Web.Infrastructure;

namespace MatBi.Web.Pages.Admin.Ai;

/// <summary>One call: who, with whom, how much. The content is not kept.</summary>
[Needs(Right.ManageAi)]
public sealed class RunModel(AiAdminService ai) : PersonPage
{
    public AiRunDetail Run { get; private set; } = null!;

    public async Task OnGetAsync(long run) => Run = await ai.RunAsync(Person, run, Ct);
}
