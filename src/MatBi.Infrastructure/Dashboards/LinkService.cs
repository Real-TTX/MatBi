using System.Security.Cryptography;
using MatBi.Core;
using MatBi.Core.Accounts;
using MatBi.Core.Dashboards;
using MatBi.Core.Data;
using MatBi.Core.Model;
using MatBi.Core.Rights;
using MatBi.Infrastructure.Accounts;
using MatBi.Infrastructure.Data;
using MatBi.Infrastructure.Model;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace MatBi.Infrastructure.Dashboards;

public sealed record LinkView(long Id, string Name, DateTime ExpiresAt, bool Expired, bool Protected, bool Rows, IReadOnlyList<string> Sites, LinkRights Rights, DateTime? LastUsedAt, uint Version);

/// <param name="Until">The last day.</param>
/// <param name="Password">Empty: the one there is stays.</param>
/// <param name="Sites">One in each line.</param>
public sealed record LinkForm(string? Name, DateOnly? Until, bool Protected, string? Password, bool Rows, string? Sites, IReadOnlyList<OpenValues> Open, uint Version);

/// <summary>A column the rights on rows look at.</summary>
/// <param name="Values">Those to choose from.</param>
public sealed record RightsColumn(long Id, string Name, string Table, ColumnType Type, IReadOnlyList<string> Values);

/// <summary>What somebody without any right on rows gets of a dashboard.</summary>
/// <param name="Columns">The columns that decide it.</param>
/// <param name="Open">What is open of them.</param>
/// <param name="Closed">The tables of the dashboard that show nothing.</param>
/// <param name="Any">Whether there is a table that shows something.</param>
public sealed record LinkScope(IReadOnlyList<RightsColumn> Columns, IReadOnlyList<(string Column, IReadOnlyList<string> Values)> Open, IReadOnlyList<string> Closed, bool Any);

/// <summary>Somebody with an address that holds.</summary>
/// <param name="Content">Null: the password is still missing.</param>
public sealed record LinkVisit(DashboardContent? Content, IReadOnlyList<string> Sites);

/// <summary>
/// The addresses that show a dashboard without signing in. Making them takes the level to manage; using one takes the switch of the administrator, the address, the time and the password, all
/// of them asked again with every request.
/// </summary>
public sealed class LinkService(MatBiDbContext db, DashboardService dashboards, QueryService queries, IDataProtectionProvider protection, TimeProvider clock)
{
    public const int MostSites = 20;
    public const int MostDays = 731;
    private const int MostValues = 500;
    private static readonly Passwords Hasher = new();
    private static readonly TimeSpan Unlocked = TimeSpan.FromHours(12);
    private readonly ITimeLimitedDataProtector _protector = protection.CreateProtector("MatBi.Link").ToTimeLimitedDataProtector();

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    /// <summary>Whether the administrator allows links without signing in at all.</summary>
    public Task<bool> AllowedAsync(CancellationToken cancel = default) => db.SystemSettings.AnyAsync(x => x.AllowLinks, cancel);

    public async Task<IReadOnlyList<LinkView>> ListAsync(Person person, long workspace, long id, CancellationToken cancel = default)
    {
        await dashboards.OpenAsync(person, workspace, id, WorkspaceLevel.Manage, cancel);
        var now = Now;
        return [.. (await db.DashboardLinks.AsNoTracking().Where(x => x.DashboardId == id).OrderBy(x => x.Name).ThenBy(x => x.Id).ToListAsync(cancel)).Select(x => View(x, now))];
    }

    public async Task<LinkView> OpenAsync(Person person, long workspace, long id, long link, CancellationToken cancel = default) => View(await FindAsync(person, workspace, id, link, cancel), Now);

    /// <returns>The secret part of the address, only now.</returns>
    public async Task<string> CreateAsync(Person person, long workspace, long id, LinkForm form, CancellationToken cancel = default)
    {
        await dashboards.OpenAsync(person, workspace, id, WorkspaceLevel.Manage, cancel);
        if (!await AllowedAsync(cancel))
        {
            throw new RuleException("Link.Off");
        }

        var token = Secrets.NewToken();
        var row = new DashboardLink { DashboardId = id, TokenHash = Secrets.Hash(token), Version = 1 };
        await FillAsync(person, workspace, row, form, cancel);
        db.DashboardLinks.Add(row);
        await db.SaveAsync(cancel);
        return token;
    }

    public async Task SaveAsync(Person person, long workspace, long id, long link, LinkForm form, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(form);
        var row = await FindAsync(person, workspace, id, link, cancel);
        db.Entry(row).Property(x => x.Version).OriginalValue = form.Version;
        row.Version = form.Version + 1;
        await FillAsync(person, workspace, row, form, cancel);
        await db.SaveAsync(cancel);
    }

    /// <summary>Gives the link another address. The old one stops at once.</summary>
    public async Task<string> RenewAsync(Person person, long workspace, long id, long link, CancellationToken cancel = default)
    {
        var row = await FindAsync(person, workspace, id, link, cancel);
        var token = Secrets.NewToken();
        (row.TokenHash, row.LastUsedAt, row.Version) = (Secrets.Hash(token), null, row.Version + 1);
        await db.SaveAsync(cancel);
        return token;
    }

    /// <summary>The link is gone at once, also for those who have it open.</summary>
    public async Task WithdrawAsync(Person person, long workspace, long id, long link, CancellationToken cancel = default)
    {
        db.DashboardLinks.Remove(await FindAsync(person, workspace, id, link, cancel));
        await db.SaveAsync(cancel);
    }

    /// <summary>What somebody without any right on rows gets of the dashboard, with these values opened. Only for those who manage the workspace.</summary>
    /// <param name="values">Also reads the values to choose from.</param>
    public async Task<LinkScope> ScopeAsync(Person person, long workspace, long id, LinkRights rights, bool values, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(rights);
        var view = await dashboards.OpenAsync(person, workspace, id, WorkspaceLevel.Manage, cancel);
        var document = (await dashboards.ContentAsync(person, workspace, id, view.Published is null ? DashboardService.Draft : null, cancel)).Document;
        var model = await ModelSnapshot.LoadAsync(db, Reading.OfLink(workspace, 0, document, rights), cancel);
        var used = document.Columns().Where(model.Columns.ContainsKey).Select(x => model.Columns[x].DataTableId).Concat(document.Measures().Where(model.Measures.ContainsKey).SelectMany(x => model.TablesOf(model.Measures[x]))).Distinct()
            .Select(x => model.Tables[x]).Where(x => x.Kind != TableKind.Calendar).ToList();
        var reaching = used.SelectMany(x => model.RulesReaching(x.Id)).ToHashSet();
        var given = rights.Open.Where(x => model.Columns.ContainsKey(x.Column)).ToDictionary(x => x.Column, x => x.Values);
        var open = given.Keys.Select(x => model.Columns[x].DataTableId).ToHashSet();
        var closed = used.Where(x => !model.IsOpen(x) || model.RulesReaching(x.Id).Any(y => !open.Contains(y))).Select(x => x.Name).Order(StringComparer.CurrentCultureIgnoreCase).ToList();
        var columns = new List<RightsColumn>();
        foreach (var column in model.RuleColumns.Union(given.Keys).Select(x => model.Columns[x]).Where(x => reaching.Contains(x.DataTableId)).OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(x => x.Id))
        {
            var known = values ? await queries.ValuesAsync(person, workspace, column.Id, limit: MostValues, cancel: cancel) : [];
            columns.Add(new RightsColumn(column.Id, column.Name, model.TableOf(column).Name, column.Type, [.. known.Where(x => x is not null).Select(x => Values.Text(x!)).Union(given.GetValueOrDefault(column.Id) ?? [])]));
        }

        return new LinkScope(columns, [.. columns.Where(x => given.ContainsKey(x.Id)).Select(x => (x.Name, given[x.Id]))], closed, closed.Count == 0 || closed.Count < used.Count);
    }

    /// <summary>Whoever comes with an address.</summary>
    /// <param name="proof">What <see cref="UnlockAsync"/> gave, for a link with a password.</param>
    /// <param name="use">Whether this counts as use of the link.</param>
    /// <returns>Null when it does not hold, whatever the reason is.</returns>
    public async Task<LinkVisit?> VisitAsync(string? token, string? proof, bool use, CancellationToken cancel = default)
    {
        if (await HoldingAsync(token, cancel) is not { } link)
        {
            return null;
        }

        if (link.PasswordHash is not null && !IsProof(link, proof))
        {
            return new LinkVisit(null, link.Sites);
        }

        var now = Now;
        if (use && (link.LastUsedAt is null || link.LastUsedAt < now.AddMinutes(-1)))
        {
            await db.DashboardLinks.Where(x => x.Id == link.Id).ExecuteUpdateAsync(x => x.SetProperty(y => y.LastUsedAt, now), cancel);
        }

        return new LinkVisit(await dashboards.WithoutAccountAsync(link.DashboardId, link.Id, link.Rights, link.Rows, cancel), link.Sites);
    }

    /// <summary>Checks the password of a link.</summary>
    /// <returns>What has to come with the next requests, for twelve hours. Null: wrong, or too many tries; which one is not said.</returns>
    public async Task<string?> UnlockAsync(string? token, string? password, CancellationToken cancel = default)
    {
        var link = await HoldingAsync(token, cancel);
        var now = Now;
        if (link?.PasswordHash is null || link.LockedUntil > now || password is not { Length: > 0 and <= Limits.Password })
        {
            Hasher.CheckNobody(password is { Length: <= Limits.Password } ? password : "");
            return null;
        }

        if (!Hasher.Check(link.PasswordHash, password))
        {
            await db.DashboardLinks.Where(x => x.Id == link.Id).ExecuteUpdateAsync(x => x.SetProperty(y => y.FailedTries, y => y.FailedTries + 1), cancel);
            var failed = await db.DashboardLinks.Where(x => x.Id == link.Id).Select(x => x.FailedTries).SingleAsync(cancel);
            if (AccountService.WaitAfter(failed) is { } wait)
            {
                var until = now + wait;
                await db.DashboardLinks.Where(x => x.Id == link.Id).ExecuteUpdateAsync(x => x.SetProperty(y => y.LockedUntil, until), cancel);
            }

            return null;
        }

        await db.DashboardLinks.Where(x => x.Id == link.Id).ExecuteUpdateAsync(x => x.SetProperty(y => y.FailedTries, 0).SetProperty(y => y.LockedUntil, (DateTime?)null), cancel);
        return _protector.Protect(Proof(link), Unlocked);
    }

    /// <summary>The link of an address, when the administrator allows links and the time is not over.</summary>
    private async Task<DashboardLink?> HoldingAsync(string? token, CancellationToken cancel)
    {
        if (token is not { Length: > 20 and < 100 } || !await AllowedAsync(cancel))
        {
            return null;
        }

        var (hash, now) = (Secrets.Hash(token), Now);
        return await db.DashboardLinks.AsNoTracking().SingleOrDefaultAsync(x => x.TokenHash == hash && x.ExpiresAt > now && x.Dashboard!.Published != null, cancel);
    }

    private bool IsProof(DashboardLink link, string? proof)
    {
        try
        {
            return proof is { Length: < 2000 } && _protector.Unprotect(proof) == Proof(link);
        }
        catch (CryptographicException)
        {
            return false; // too old, made up or of another installation
        }
    }

    /// <summary>Names the link and its password, so that another password ends what the old one has opened.</summary>
    private static string Proof(DashboardLink link) => FormattableString.Invariant($"{link.Id} {Convert.ToHexString(Secrets.Hash(link.PasswordHash!))}");

    private async Task<DashboardLink> FindAsync(Person person, long workspace, long id, long link, CancellationToken cancel)
    {
        await dashboards.OpenAsync(person, workspace, id, WorkspaceLevel.Manage, cancel);
        return await db.DashboardLinks.SingleOrDefaultAsync(x => x.Id == link && x.DashboardId == id, cancel) ?? throw new NotFoundException();
    }

    private async Task FillAsync(Person person, long workspace, DashboardLink row, LinkForm form, CancellationToken cancel)
    {
        row.Name = AccountService.ReadName(form.Name, most: Limits.Name);
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(Now, LocalTime.Zone));
        if (form.Until is not { } until || until < today || until > today.AddDays(MostDays))
        {
            throw new RuleException("Link.Until", "Until");
        }

        row.ExpiresAt = LocalTime.StartOf(until.AddDays(1));
        if (!form.Protected)
        {
            row.PasswordHash = null;
        }
        else if (!string.IsNullOrEmpty(form.Password) || row.PasswordHash is null)
        {
            Passwords.Demand(form.Password, "");
            row.PasswordHash = Hasher.Hash(form.Password!);
        }

        (row.Rows, row.Sites) = (form.Rows, ReadSites(form.Sites));
        var model = await ModelSnapshot.LoadAsync(db, workspace, person, WorkspaceLevel.Manage, cancel);
        var open = new List<OpenValues>();
        foreach (var one in form.Open.Where(x => x.Values.Count > 0))
        {
            var column = model.Columns.GetValueOrDefault(one.Column) ?? throw new RuleException("Rule.Choose");
            var values = one.Values.Distinct().ToList();
            if (values.Count > MostValues || open.Exists(x => x.Column == one.Column))
            {
                throw new RuleException("Query.TooMuch");
            }

            QueryValues.Read(values, new FormulaSql(model, new Arguments()).Column(column, "f").Type);
            open.Add(new OpenValues(column.Id, values));
        }

        row.Rights = new LinkRights(open);
    }

    /// <summary>Reads the sites a frame may stand in. What is kept goes into a header, so only the bare origin is taken.</summary>
    private static List<string> ReadSites(string? text)
    {
        var sites = new List<string>();
        foreach (var line in (text ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!Uri.TryCreate(line.Contains("://", StringComparison.Ordinal) ? line : "https://" + line, UriKind.Absolute, out var site) || site.Scheme is not ("http" or "https") || site.HostNameType is not (UriHostNameType.Dns or UriHostNameType.IPv4)
                || site.UserInfo.Length > 0 || !site.IdnHost.All(x => char.IsAsciiLetterOrDigit(x) || x is '.' or '-'))
            {
                throw new RuleException("Link.Site", "Sites", line.Length > 60 ? line[..60] : line);
            }

            sites.Add($"{site.Scheme}://{site.IdnHost}{(site.IsDefaultPort ? "" : FormattableString.Invariant($":{site.Port}"))}");
        }

        sites = [.. sites.Distinct()];
        return sites.Count <= MostSites ? sites : throw new RuleException("Link.Sites", "Sites", MostSites);
    }

    private static LinkView View(DashboardLink row, DateTime now) => new(row.Id, row.Name, row.ExpiresAt, row.ExpiresAt <= now, row.PasswordHash is not null, row.Rows, row.Sites, row.Rights, row.LastUsedAt, row.Version);
}
