using MatBi.Core.Rights;
using MatBi.Infrastructure.Ai;
using MatBi.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatBi.Web.Pages.Admin.Ai;

/// <summary>The own provider: address, key, model. The models are loaded with what is stored, so saving comes first.</summary>
[Needs(Right.ManageAi)]
public sealed class ProviderModel(AiAdminService ai) : PersonPage
{
    [BindProperty]
    public string? Preset { get; set; } = "openai";

    [BindProperty]
    public string? Address { get; set; }

    [BindProperty]
    public string? Key { get; set; }

    [BindProperty]
    public bool RemoveKey { get; set; }

    [BindProperty]
    public string? Model { get; set; }

    [BindProperty]
    public uint Version { get; set; }

    public bool Stored { get; private set; }

    public bool HasKey { get; private set; }

    public IReadOnlyList<Choice>? Models { get; private set; }

    public IReadOnlyList<Choice> Presets { get; } = [.. AiPresets.All.Select(x => new Choice(x.Id, x.Name)), new Choice(AiPresets.Custom, T("Ai.Own"))];

    /// <param name="models">1 asks the provider for its models.</param>
    public async Task OnGetAsync(int models)
    {
        await LoadAsync(true);
        if (Stored && models == 1)
        {
            await TryAsync(async () => Models = [.. (await ai.ModelsAsync(Person, Ct)).Select(x => new Choice(x, x))]);
        }
    }

    public async Task<IActionResult> OnPostAsync()
    {
        if (await TryAsync(() => ai.SaveProfileAsync(Person, new AiProfileForm(Preset, Address, Key, RemoveKey, Model, Version), Ct)))
        {
            Flash(T("Page.Saved"));
            return Redirect(string.IsNullOrWhiteSpace(Model) ? "/admin/ai/provider?models=1" : "/admin/ai");
        }

        await LoadAsync(Conflicted);
        return Page();
    }

    public async Task<IActionResult> OnPostDeleteAsync()
    {
        await ai.RemoveProfileAsync(Person, Ct);
        Flash(T("Page.Removed"));
        return Redirect("/admin/ai");
    }

    private async Task LoadAsync(bool values)
    {
        if (await ai.ProfileAsync(Person, Ct) is not { } profile)
        {
            return;
        }

        (Stored, HasKey) = (true, profile.HasKey);
        if (values)
        {
            (Preset, Address, Model, Version) = (profile.Preset, profile.Url, profile.Model, profile.Version);
        }
    }
}
