using System.Globalization;
using System.Text.Json;
using MatBi.Infrastructure.Dashboards;
using MatBi.Infrastructure.Data;
using MatBi.Infrastructure.Instance;
using MatBi.Web.Infrastructure;
using MatPlatform;

namespace MatBi.Web.Platform;

/// <summary>
/// MatBi as an app of the platform contract (MatDesign docs/PLATFORM.md, contract 2): how a consumer such as MatOS shows it, what it uses from other apps, what it adds
/// to a home screen, its few settings and buttons. The values come from <see cref="InstanceService"/>.
/// </summary>
public sealed class MatBiPlatform(InstanceService instance, HomeService home, DatabaseStarter database, ILogger<MatBiPlatform> log) : IMatPlatformState, IMatPlatformConfiguration, IMatPlatformActions, IMatPlatformHealth, IMatPlatformWidgets
{
    /// <summary>The key figures everybody sees who opens MatOS, and those of the person whose token the shell sends.</summary>
    private const string Numbers = "numbers";
    private const string Mine = "mine";

    public const string AppId = "matbi";
    public const string Accent = "#6d5df6";
    public const string Mark = "/img/favicon.svg";

    /// <param name="o">Gets the description.</param>
    /// <param name="publicUrl">The value of <c>MAT_PUBLIC_URL</c>: while it is set, the field is fixed.</param>
    public static void Describe(MatPlatformBuilder o, string? publicUrl)
    {
        ArgumentNullException.ThrowIfNull(o);
        var T = o.T;
        o.App(AppId, "MatBi", T("Daten auswerten und als Dashboard teilen", "Analyse data and share it as a dashboard"), AppVersion.Current, Mark, Accent, "/");
        o.Consumes(MatCapabilities.IdentityOidc, optional: true);
        o.Consumes(MatCapabilities.MailSmtp, optional: true);
        o.Consumes(MatCapabilities.AiOpenAi, optional: true);
        o.Consumes(MatCapabilities.Notify, optional: true);
        o.Consumes(MatAiTools.Capability, optional: true, label: T("Antwortet im Chat von", "Answers in the chat of"), parameters: new Dictionary<string, string> { ["path"] = MatAiTools.Path });

        o.Launcher("matbi", "MatBi", Mark, "/");
        o.QuickAction("matbi", T("Arbeitsbereiche", "Workspaces"), "briefcase", url: "/workspaces");
        o.Widget(new MatWidget("overview", "MatBi", MatWidgetKinds.Tiles, "medium")
        {
            Items = ["workspaces", "people"],
            Icon = "briefcase",
            Url = "/workspaces",
            Audience = MatAudience.Admin,
        });
        o.Widget(new MatWidget(Numbers, T("Kennzahlen", "Key figures"), MatWidgetKinds.List, "medium") { Icon = "chart-column", Url = "/", Refresh = 60, Audience = MatAudience.Everyone });
        o.Widget(new MatWidget(Mine, T("Meine Kennzahlen", "My key figures"), MatWidgetKinds.List, "medium") { Icon = "chart-column", Url = "/", Refresh = 60, Audience = MatAudience.Person });

        o.Page("overview", T("Übersicht", "Overview"), "dashboard",
            MatSection.Tiles("workspaces", "people", "groups", "invitations", "mails", "lastActivity"),
            MatSection.Actions("openApp", "openPeople", "openConnections", "openSystem", "cleanUp"));
        o.Page("settings", T("Einstellungen", "Settings"), "settings", MatSection.Form(T("Allgemein", "General"), "publicUrl"));

        o.Tile("workspaces", T("Arbeitsbereiche", "Workspaces"), icon: "briefcase");
        o.Tile("people", T("Personen", "People"), icon: "users");
        o.Tile("groups", T("Gruppen", "Groups"), icon: "users");
        o.Tile("invitations", T("Offene Einladungen", "Open invitations"), icon: "mail");
        o.Tile("mails", T("Mails", "Mails"), "status", icon: "mail");
        o.Tile("lastActivity", T("Zuletzt benutzt", "Last used"), "time", icon: "activity");

        var address = new MatField("publicUrl", T("Öffentliche Adresse", "Public address"), "url")
        {
            Max = 300,
            Placeholder = "https://bi.example.com",
            Hint = T("Für Links in Mails; leer: die Adresse des Aufrufs.", "For links in mails; empty: the address of the request."),
        };
        o.Field(publicUrl is null ? address : address with { Fixed = true, Hint = T("Festgelegt durch MAT_PUBLIC_URL.", "Set by MAT_PUBLIC_URL.") });

        o.LinkAction("openApp", T("Öffnen", "Open"), "external", "/");
        o.LinkAction("openPeople", T("Personen", "People"), "users", "/admin/people");
        o.LinkAction("openConnections", T("Verbindungen", "Connections"), "plug", "/admin/connections");
        o.LinkAction("openSystem", T("System", "System"), "settings", "/admin/system");
        o.PostAction("cleanUp", T("Aufräumen", "Clean up"), "broom", T("Beendete Sitzungen und abgelaufene Einladungen jetzt entfernen?", "Remove ended sessions and expired invitations now?"));

        o.Role("admin", T("Administrator", "Administrator"));
        o.Role("creator", T("Ersteller", "Creator"));
        o.Role("member", T("Mitglied", "Member"));
    }

    /// <summary>The key alone never gives the numbers of a person: a shell needs their own token for them.</summary>
    public async Task<IReadOnlyList<MatWidgetItem>?> GetWidgetAsync(string id, MatPlatformCall call, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(call);
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(call.Language); // holds until this method is through
        IReadOnlyList<HomeLine>? lines = id switch
        {
            Numbers => await home.EveryoneAsync(ct),
            Mine => MatApiAccess.IsMachine(call.Http) || await home.PersonOfAsync(call.Caller, ct) is not { } person ? [] : await home.MineAsync(person, ct),
            _ => null,
        };
        return lines is null ? null : [.. lines.Select(HomeWords.Of).Take(HomeService.MostForEveryone).Select(x => new MatWidgetItem(x.Title)
        {
            Subtitle = x.Value is null ? x.More ?? call.T("Dashboard", "Dashboard") : x.More is null ? x.Value : $"{x.Value} · {x.More}",
            Icon = x.Value is null ? "dashboard" : "chart-column",
            Url = x.Url,
            Level = x.Failed ? "warn" : "ok",
        })];
    }

    public async Task<IReadOnlyList<MatHealthCheck>> CheckHealthAsync(MatPlatformCall call, CancellationToken ct) => await database.IsAnsweringAsync(ct)
        ? [new MatHealthCheck("database", "ok")]
        : [new MatHealthCheck("database", "down", call.T("Die Datenbank ist nicht erreichbar.", "The database cannot be reached."))];

    public async Task<IReadOnlyDictionary<string, MatStateValue>> GetStateAsync(MatPlatformCall call, CancellationToken ct)
    {
        var n = await instance.NumbersAsync(ct);
        return new Dictionary<string, MatStateValue>
        {
            ["workspaces"] = new(n.Workspaces),
            ["people"] = new(n.People),
            ["groups"] = new(n.Groups),
            ["invitations"] = new(n.Invitations),
            ["mails"] = n.MailsFailed > 0 ? new MatStateValue("warn", Text: call.T($"{n.MailsFailed} nicht zugestellt", $"{n.MailsFailed} not delivered")) : new MatStateValue("ok", Text: call.T("In Ordnung", "Fine")),
            ["lastActivity"] = new(n.LastSeenAt is { } last ? new DateTimeOffset(DateTime.SpecifyKind(last, DateTimeKind.Utc)) : null),
        };
    }

    public async Task<IReadOnlyDictionary<string, object?>> GetConfigurationAsync(MatPlatformCall call, CancellationToken ct) =>
        new Dictionary<string, object?> { ["publicUrl"] = await instance.PublicUrlAsync(ct) ?? "" };

    /// <summary>Returns the messages per field; empty when everything was saved.</summary>
    public async Task<IReadOnlyDictionary<string, string>> ConfigureAsync(IReadOnlyDictionary<string, JsonElement> values, MatPlatformCall call, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(values);
        var errors = new Dictionary<string, string>();
        foreach (var (key, value) in values)
        {
            if (key != "publicUrl" || value.ValueKind is not (JsonValueKind.String or JsonValueKind.Null))
            {
                errors[key] = call.T("Dieser Wert passt nicht.", "This value does not fit.");
            }
            else if (instance.PublicUrlFixed)
            {
                errors[key] = call.T("Festgelegt durch MAT_PUBLIC_URL.", "Set by MAT_PUBLIC_URL.");
            }
        }

        if (errors.Count == 0 && values.TryGetValue("publicUrl", out var url))
        {
            try
            {
                await instance.SavePublicUrlAsync(url.GetString(), ct);
                log.LogInformation("The public address was changed through the platform interface by {Caller}", call.Caller);
            }
            catch (RuleException ex)
            {
                errors["publicUrl"] = call.T(TextCatalog.Get("de", ex.Key), TextCatalog.Get("en", ex.Key));
            }
        }

        return errors;
    }

    public async Task<MatActionResult?> RunActionAsync(string id, MatPlatformCall call, CancellationToken ct)
    {
        if (id != "cleanUp")
        {
            return null;
        }

        var gone = await instance.CleanUpAsync(ct);
        return new MatActionResult(true, call.T($"Aufgeräumt: {gone} Einträge entfernt.", $"Cleaned up: {gone} entries removed."));
    }
}
