using System.Collections.Concurrent;
using MatBi.Core;
using MatBi.Core.Accounts;
using MatBi.Core.Dashboards;
using MatBi.Core.Model;
using MatBi.Core.Rights;
using MatBi.Infrastructure.Data;
using MatBi.Infrastructure.Model;
using MatBi.Infrastructure.Reports;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBi.Infrastructure.Dashboards;

/// <summary>What of a dashboard stands on a start page.</summary>
/// <param name="Tiles">The key figures to choose from.</param>
/// <param name="Mine">The tiles on the start page of the person. Empty text: the dashboard itself.</param>
/// <param name="Everyone">Those everybody sees in MatOS. Null: the person does not decide that.</param>
public sealed record HomeChoice(DashboardView Dashboard, IReadOnlyList<DashboardTile> Tiles, BoardNames Names, IReadOnlyList<string> Mine, IReadOnlyList<string>? Everyone);

/// <summary>A line of a start page.</summary>
/// <param name="Tile">Null: the dashboard itself, without a number.</param>
/// <param name="Problem">Why there is no number. It is always said and never shown as 0.</param>
public sealed record HomeLine(long Workspace, long Dashboard, string Name, DashboardTile? Tile, BoardNames Names, TileData? Data, RuleException? Problem);

/// <summary>
/// Key figures and dashboards on a start page: the own ones of a person, in MatBi and for a shell that asks with the token of that person, and those that everybody sees who opens MatOS. The
/// shell does not say who is looking there. So these are read like a link without an account, and a number that depends on who looks is not shown at all.
/// </summary>
public sealed class HomeService(MatBiDbContext db, DashboardService dashboards, TileService tiles, HomeNumbers numbers)
{
    /// <summary>A list on the home screen of MatOS has eight lines.</summary>
    public const int MostForEveryone = 8;
    public const int MostOfOne = 12;

    public async Task<HomeChoice> OpenAsync(Person person, long workspace, long id, CancellationToken cancel = default)
    {
        var content = await dashboards.ContentAsync(person, workspace, id, cancel: cancel);
        var known = await db.HomePins.AsNoTracking().Where(x => x.DashboardId == id && (x.AccountId == person.Id || x.AccountId == null)).ToListAsync(cancel);
        var figures = content.Document.Tiles.Where(ReportService.IsFigure).ToList();
        return new HomeChoice(content.Dashboard, figures, await tiles.NamesAsync(content, cancel), Of(person.Id), content.Dashboard.Level >= WorkspaceLevel.Manage ? Of(null) : null);

        IReadOnlyList<string> Of(long? account) => [.. known.Where(x => x.AccountId == account && (x.Tile.Length == 0 || figures.Any(y => y.Id == x.Tile))).OrderBy(x => x.Id).Select(x => x.Tile)];
    }

    /// <param name="everyone">Null: that stays as it is.</param>
    public async Task SaveAsync(Person person, long workspace, long id, IReadOnlyList<string> mine, IReadOnlyList<string>? everyone, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(mine);
        var choice = await OpenAsync(person, workspace, id, cancel);
        if (everyone is not null && choice.Everyone is null)
        {
            throw new ForbiddenException();
        }

        if (everyone is { Count: > 0 } && choice.Dashboard.Published is null)
        {
            throw new RuleException("Home.NotPublished", "Everyone");
        }

        await PutAsync(person.Id, mine, MostOfOne, "Mine");
        if (everyone is not null)
        {
            await PutAsync(null, everyone, MostForEveryone, "Everyone");
        }

        await db.SaveAsync(cancel);

        async Task PutAsync(long? account, IReadOnlyList<string> wanted, int most, string field)
        {
            if (wanted.Any(x => x.Length > 0 && choice.Tiles.All(y => y.Id != x)))
            {
                throw new RuleException("Rule.Choose", field);
            }

            var there = await db.HomePins.Where(x => x.DashboardId == id && x.AccountId == account).ToListAsync(cancel);
            db.HomePins.RemoveRange(there.Where(x => !wanted.Contains(x.Tile)));
            var fresh = wanted.Distinct().Where(x => there.All(y => y.Tile != x)).ToList();
            if (fresh.Count > 0 && await db.HomePins.CountAsync(x => x.AccountId == account && x.DashboardId != id, cancel) + wanted.Distinct().Count() > most)
            {
                throw new RuleException("Home.TooMany", field, most);
            }

            db.HomePins.AddRange(fresh.Select(x => new HomePin { DashboardId = id, AccountId = account, Tile = x }));
        }
    }

    /// <summary>The start page of a person, with their rights. What is no longer shared with them is left out.</summary>
    public async Task<IReadOnlyList<HomeLine>> MineAsync(Person person, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(person);
        return await LinesAsync(person.Id, (from, pin, ct) => from.ContentAsync(person, pin.Dashboard!.WorkspaceId, pin.DashboardId, cancel: ct), cancel);
    }

    /// <summary>What everybody sees who opens MatOS.</summary>
    public Task<IReadOnlyList<HomeLine>> EveryoneAsync(CancellationToken cancel = default) =>
        LinesAsync(null, (from, pin, ct) => from.WithoutAccountAsync(pin.DashboardId, 0, new LinkRights([]), false, ct), cancel);

    /// <summary>The person a token of MatIdentity names. Null: nobody here, or an account that is switched off.</summary>
    public async Task<Person?> PersonOfAsync(string subject, CancellationToken cancel = default) =>
        await db.Accounts.AsNoTracking().Where(x => x.IdentitySubject == subject && !x.Disabled).Select(x => new Person(x.Id, x.Name, x.Email, x.Language, x.Role)).SingleOrDefaultAsync(cancel);

    private async Task<IReadOnlyList<HomeLine>> LinesAsync(long? account, Func<DashboardService, HomePin, CancellationToken, Task<DashboardContent>> open, CancellationToken cancel)
    {
        var pins = await db.HomePins.AsNoTracking().Include(x => x.Dashboard).Where(x => x.AccountId == account).OrderBy(x => x.Id).ToListAsync(cancel);
        var lines = new List<(HomeLine Line, Task<HomeLine>? Number)>();
        var models = new Dictionary<long, ModelSnapshot>(); // rights on rows count from the moment they are given or taken, so they are read every time too
        foreach (var pin in pins)
        {
            DashboardContent content;
            try
            {
                content = await open(dashboards, pin, cancel); // asked every time: what is taken away is gone at once
            }
            catch (NotFoundException)
            {
                continue;
            }

            var tile = pin.Tile.Length == 0 ? null : content.Document.Tiles.FirstOrDefault(x => x.Id == pin.Tile && ReportService.IsFigure(x));
            if (tile is null && pin.Tile.Length > 0)
            {
                continue; // no longer in the dashboard
            }

            var line = new HomeLine(content.Dashboard.Workspace, pin.DashboardId, content.Dashboard.Name, tile, new BoardNames(new Dictionary<long, BoardColumn>(), new Dictionary<long, ResultMeasure>()), null, null);
            if (tile is null)
            {
                lines.Add((line, null));
                continue;
            }

            if (!models.TryGetValue(line.Workspace, out var model) || content.Reading.Only is not null)
            {
                models[line.Workspace] = model = await ModelSnapshot.LoadAsync(db, content.Reading, cancel);
            }

            lines.Add(account is null && DependsOnRights(model, tile) ? (line with { Problem = new RuleException("Home.Limited") }, null)
                : (line, numbers.Ask(new HomeKey(pin.Id, content.Number ?? -content.Dashboard.Revision, model.RightsStamp()), (services, ct) => ReadAsync(services, line, pin, open, ct))));
        }

        await Task.WhenAny(Task.WhenAll(lines.Select(x => x.Number).OfType<Task>()), Task.Delay(HomeNumbers.Patience, cancel));
        return [.. lines.Select(x => x.Number is null ? x.Line : x.Number.IsCompletedSuccessfully ? x.Number.Result : x.Line with { Problem = new RuleException(x.Number.IsCompleted ? "Tile.Failed" : "Home.Slow") })];
    }

    private static async Task<HomeLine> ReadAsync(IServiceProvider services, HomeLine line, HomePin pin, Func<DashboardService, HomePin, CancellationToken, Task<DashboardContent>> open, CancellationToken cancel)
    {
        var content = await open(services.GetRequiredService<DashboardService>(), pin, cancel);
        var read = await services.GetRequiredService<PrintService>().TileAsync(content, line.Tile!, [], 1, cancel);
        return line with { Names = read.Data?.Names ?? line.Names, Data = read.Data, Problem = read.Problem };
    }

    /// <summary>Whether rights on rows reach the number: then it is another one for everybody, and nobody can say whose it should be.</summary>
    private static bool DependsOnRights(ModelSnapshot model, DashboardTile tile) =>
        tile.AllMeasures().Where(model.Measures.ContainsKey).SelectMany(x => model.TablesOf(model.Measures[x])).Concat(tile.Columns().Where(model.Columns.ContainsKey).Select(x => model.Columns[x].DataTableId)).Distinct()
            .Any(x => !model.IsOpen(model.Tables[x]) || model.RulesReaching(x).Count > 0 || model.RestrictedSources(model.Tables[x]).Count > 0);
}

/// <param name="Rights">What the rights on rows let through, so that another right is another number.</param>
internal sealed record HomeKey(long Pin, int Version, string Rights);

/// <summary>
/// The numbers of the start pages for a short while. A shell waits three seconds for an answer: what takes longer is calculated to its end all the same and is there the next time.
/// </summary>
public sealed class HomeNumbers(IServiceScopeFactory scopes, TimeProvider clock)
{
    /// <summary>How long an answer waits for all of its numbers.</summary>
    internal static readonly TimeSpan Patience = TimeSpan.FromSeconds(1.5);
    private static readonly TimeSpan Fresh = TimeSpan.FromSeconds(90);
    private static readonly TimeSpan Longest = TimeSpan.FromMinutes(1);
    private readonly ConcurrentDictionary<HomeKey, Entry> _known = new();

    private sealed class Entry(Lazy<Task<HomeLine>> line)
    {
        public Lazy<Task<HomeLine>> Line { get; } = line;
        public DateTimeOffset? DoneAt { get; set; }
    }

    internal Task<HomeLine> Ask(HomeKey key, Func<IServiceProvider, CancellationToken, Task<HomeLine>> read)
    {
        var now = clock.GetUtcNow();
        foreach (var (old, entry) in _known.Where(x => x.Value.DoneAt < now - Fresh))
        {
            _known.TryRemove(new KeyValuePair<HomeKey, Entry>(old, entry));
        }

        return _known.GetOrAdd(key, _ =>
        {
            Entry entry = null!;
            return entry = new Entry(new Lazy<Task<HomeLine>>(() => Task.Run(async () =>
            {
                using var end = new CancellationTokenSource(Longest);
                try
                {
                    await using var scope = scopes.CreateAsyncScope();
                    return await read(scope.ServiceProvider, end.Token);
                }
                finally
                {
                    entry.DoneAt = clock.GetUtcNow();
                }
            })));
        }).Line.Value;
    }
}
