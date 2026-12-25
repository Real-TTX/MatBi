using System.Linq.Expressions;
using System.Text.Json;
using MatBi.Core;
using MatBi.Core.Accounts;
using MatBi.Core.Dashboards;
using MatBi.Core.Rights;
using MatBi.Infrastructure.Accounts;
using MatBi.Infrastructure.Data;
using MatBi.Infrastructure.Model;
using MatBi.Infrastructure.Workspaces;
using Microsoft.EntityFrameworkCore;

namespace MatBi.Infrastructure.Dashboards;

/// <summary>A dashboard in a list or above its tiles. Who only looks hears nothing about the draft.</summary>
/// <param name="Published">The version people see. Null: only the draft exists.</param>
/// <param name="Changed">The draft says something else than the published version.</param>
/// <param name="Place">The workspace. Null: the person has nothing but this dashboard and learns nothing of the rest, not even its name.</param>
/// <param name="Level">What the person may do with this dashboard: what the workspace allows, or what the dashboard itself allows them.</param>
/// <param name="ChangedAt">For those who only look: when it was published.</param>
public sealed record DashboardView(long Id, long Workspace, WorkspaceView? Place, WorkspaceLevel Level, string Name, string? Description, int? Published, DateTime? PublishedAt, bool Changed, bool Favourite, int Revision, uint Version, DateTime ChangedAt)
{
    public bool Edits => Level >= WorkspaceLevel.Edit;

    /// <summary>Whether the person also edits the workspace: only then they copy or delete the dashboard, and choose from everything.</summary>
    public bool Owns => Place?.Level >= WorkspaceLevel.Edit;

    /// <summary>Only the people of its own list see it.</summary>
    public bool Limited { get; init; }

    /// <summary>Where which tile stands on the first page, for a small drawing. Only in lists.</summary>
    public IReadOnlyList<DashboardTile> Sketch { get; init; } = [];
}

public sealed record DashboardForm(string? Name, string? Description, uint Version);

public sealed record DraftView(DashboardView Dashboard, DashboardDocument Document, Reading Reading);

/// <param name="Number">Null: the draft.</param>
/// <param name="Reading">With which rights its numbers are read.</param>
public sealed record DashboardContent(DashboardView Dashboard, DashboardDocument Document, int? Number, Reading Reading)
{
    /// <summary>Whether the rows behind a number may be looked at.</summary>
    public bool Rows { get; init; } = true;
}

public sealed record VersionLine(int Number, DateTime At, string? By, bool Current, int Pages, int Tiles);

/// <summary>
/// Dashboards with their draft and their published versions. Making them takes the level to edit, looking at a published one the level to view: in the workspace or, as <see cref="DashboardAccess"/>
/// says, for this one alone. Everything asks <see cref="ViewAsync"/>.
/// </summary>
public sealed class DashboardService(MatBiDbContext db, WorkspaceService workspaces, TimeProvider clock)
{
    /// <summary>The largest picture somebody may upload.</summary>
    public const int LargestImage = 3 * 1024 * 1024;
    public const int MostImages = 500;

    /// <summary>Older ones go.</summary>
    public const int MostVersions = 50;

    /// <summary>What stands in the address for the draft.</summary>
    public const string Draft = "draft";

    /// <summary>The dashboards of a workspace, the favourites of the person first.</summary>
    public async Task<IReadOnlyList<DashboardView>> ListAsync(Person person, long workspace, string? search = null, CancellationToken cancel = default)
    {
        var place = await workspaces.OpenAsync(person, workspace, cancel: cancel);
        search = string.IsNullOrWhiteSpace(search) ? null : search.Trim().ToLowerInvariant();
        return await ViewAsync(person, [place], x => x.WorkspaceId == workspace && (search == null || x.Name.ToLower().Contains(search) || x.Description!.ToLower().Contains(search)), true, cancel);
    }

    /// <summary>Every dashboard the person may see and that is published or a favourite, the favourites first and then the newest.</summary>
    public async Task<IReadOnlyList<DashboardView>> HomeAsync(Person person, CancellationToken cancel = default)
    {
        var all = await ViewAsync(person, await workspaces.ListAsync(person, cancel: cancel), x => x.Published != null || x.Favourites.Any(y => y.AccountId == person.Id), true, cancel);
        return [.. all.OrderByDescending(x => x.Favourite).ThenByDescending(x => x.PublishedAt)];
    }

    /// <summary>The dashboards the person has without their workspace.</summary>
    public async Task<IReadOnlyList<DashboardView>> SharedAsync(Person person, CancellationToken cancel = default) =>
        [.. (await ViewAsync(person, await workspaces.ListAsync(person, cancel: cancel), x => x.Access.Any(), true, cancel)).Where(x => x.Place is null)];

    /// <exception cref="NotFoundException">It does not exist, is not shared with the person, or it is not published and the person only looks.</exception>
    /// <exception cref="ForbiddenException">The person may see it, but not do this.</exception>
    public async Task<DashboardView> OpenAsync(Person person, long workspace, long id, WorkspaceLevel least = WorkspaceLevel.View, CancellationToken cancel = default)
    {
        IReadOnlyList<WorkspaceView> places = await workspaces.SeenAsync(person, workspace, cancel) is { } place ? [place] : [];
        var view = (await ViewAsync(person, places, x => x.Id == id && x.WorkspaceId == workspace, false, cancel)).SingleOrDefault() ?? throw new NotFoundException();
        return view.Level >= least ? view : throw new ForbiddenException();
    }

    /// <summary>With which rights somebody who edits the dashboard reads numbers, also for what is not stored yet.</summary>
    public async Task<Reading> ReadingAsync(Person person, long workspace, long id, CancellationToken cancel = default) => await ReadingAsync(person, await OpenAsync(person, workspace, id, WorkspaceLevel.Edit, cancel), cancel);

    public async Task<long> CreateAsync(Person person, long workspace, DashboardForm form, DashboardDocument? document = null, CancellationToken cancel = default)
    {
        await workspaces.OpenAsync(person, workspace, WorkspaceLevel.Edit, cancel);
        var row = new Dashboard { WorkspaceId = workspace, Draft = DashboardRules.Normalise(document ?? new DashboardDocument()), Revision = 1, Version = 1 };
        Fill(row, form);
        db.Dashboards.Add(row);
        await db.SaveChangesAsync(cancel);
        return row.Id;
    }

    /// <summary>Name and description. They count at once.</summary>
    public async Task SaveAsync(Person person, long workspace, long id, DashboardForm form, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(form);
        var (row, _) = await FindAsync(person, workspace, id, cancel);
        db.Entry(row).Property(x => x.Version).OriginalValue = form.Version;
        row.Version = form.Version + 1;
        Fill(row, form);
        await db.SaveAsync(cancel);
    }

    /// <summary>What the editor works on.</summary>
    public async Task<DraftView> DraftAsync(Person person, long workspace, long id, CancellationToken cancel = default)
    {
        var view = await OpenAsync(person, workspace, id, WorkspaceLevel.Edit, cancel);
        var row = await db.Dashboards.AsNoTracking().SingleAsync(x => x.Id == id, cancel);
        return new DraftView(view with { Revision = row.Revision }, row.Draft, await ReadingAsync(person, view, cancel));
    }

    /// <summary>Saves the draft and gives back its new revision.</summary>
    /// <param name="revision">The one the person started from.</param>
    /// <exception cref="ConflictException">Somebody else has saved in the meantime.</exception>
    public async Task<int> SaveDraftAsync(Person person, long workspace, long id, DashboardDocument document, int revision, CancellationToken cancel = default)
    {
        document = DashboardRules.Normalise(document);
        var (row, view) = await FindAsync(person, workspace, id, cancel);
        if (row.Revision - revision is (0 or 1) && Same(row.Draft, document))
        {
            return row.Revision; // nothing new, or the answer to the saving before was lost on its way
        }

        await NextAsync(person, view, row, document, revision, cancel);
        await db.SaveAsync(cancel);
        return row.Revision;
    }

    /// <summary>Puts one more tile below the others of the first page of the draft.</summary>
    /// <returns>The name the tile has there.</returns>
    public async Task<string> AddTileAsync(Person person, long workspace, long id, DashboardTile tile, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(tile);
        var draft = await DraftAsync(person, workspace, id, cancel);
        var (document, page) = (draft.Document, draft.Document.Pages[0]);
        var taken = document.Tiles.Select(x => x.Id).ToHashSet();
        var name = Enumerable.Range(1, taken.Count + 1).Select(x => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"t{x}")).First(x => !taken.Contains(x));
        var next = document with { Pages = [page with { Tiles = [.. page.Tiles, tile with { Id = name, X = 0, Y = page.Tiles.Select(x => x.Y + x.H).DefaultIfEmpty().Max() }] }, .. document.Pages.Skip(1)] };
        await SaveDraftAsync(person, workspace, id, next, draft.Dashboard.Revision, cancel);
        return name;
    }

    /// <summary>Makes the draft the version people see. Gives back its number.</summary>
    public async Task<int> PublishAsync(Person person, long workspace, long id, int revision, CancellationToken cancel = default)
    {
        var (row, view) = await FindAsync(person, workspace, id, cancel);
        if (row.Revision != revision)
        {
            throw new ConflictException();
        }

        if (row.PublishedRevision == revision && row.Published is { } same)
        {
            return same;
        }

        var model = await ModelSnapshot.LoadAsync(db, await ReadingAsync(person, view, cancel), cancel);
        var images = await db.DashboardImages.Where(x => x.WorkspaceId == workspace).Select(x => x.Id).ToListAsync(cancel);
        DashboardModel.Demand(model, row.Draft, images);
        var number = (await db.DashboardVersions.Where(x => x.DashboardId == id).MaxAsync(x => (int?)x.Number, cancel) ?? 0) + 1;
        db.DashboardVersions.Add(new DashboardVersion { DashboardId = id, Number = number, Document = row.Draft, PublishedAt = clock.GetUtcNow().UtcDateTime, AccountId = person.Id });
        (row.Published, row.PublishedRevision) = (number, revision);
        row.Version++; // two who publish at the same moment do not both win
        await using var transaction = await db.Database.BeginTransactionAsync(cancel);
        try
        {
            await db.SaveAsync(cancel);
        }
        catch (DbUpdateException ex) when (AccountService.IsDuplicate(ex))
        {
            throw new ConflictException(ex);
        }

        await db.DashboardVersions.Where(x => x.DashboardId == id && x.Number <= number - MostVersions).ExecuteDeleteAsync(cancel);
        await transaction.CommitAsync(cancel);
        return number;
    }

    /// <summary>The draft becomes what the published version says.</summary>
    public async Task DiscardAsync(Person person, long workspace, long id, int revision, CancellationToken cancel = default)
    {
        var (row, view) = await FindAsync(person, workspace, id, cancel);
        var document = await VersionAsync(id, row.Published ?? throw new RuleException("Dashboard.NotPublished"), cancel);
        await NextAsync(person, view, row, document, revision, cancel);
        row.PublishedRevision = row.Revision;
        await db.SaveAsync(cancel);
    }

    /// <summary>An earlier version becomes the draft. People see it once it is published.</summary>
    public async Task RestoreAsync(Person person, long workspace, long id, int number, int revision, CancellationToken cancel = default)
    {
        var (row, view) = await FindAsync(person, workspace, id, cancel);
        var document = await VersionAsync(id, number, cancel);
        await NextAsync(person, view, row, document, revision, cancel);
        if (number == row.Published)
        {
            row.PublishedRevision = row.Revision;
        }

        await db.SaveAsync(cancel);
    }

    public async Task<IReadOnlyList<VersionLine>> VersionsAsync(Person person, long workspace, long id, CancellationToken cancel = default)
    {
        var view = await OpenAsync(person, workspace, id, WorkspaceLevel.Edit, cancel);
        var rows = await db.DashboardVersions.AsNoTracking().Where(x => x.DashboardId == id).OrderByDescending(x => x.Number).Select(x => new { x.Number, x.PublishedAt, By = x.Account!.Name, x.Document }).ToListAsync(cancel);
        return [.. rows.Select(x => new VersionLine(x.Number, x.PublishedAt, view.Place is null ? null : x.By, x.Number == view.Published, x.Document.Pages.Count, x.Document.Tiles.Count()))];
    }

    /// <summary>What there is to look at.</summary>
    /// <param name="version">Empty for the published one, <see cref="Draft"/> or a number. Anything but the published one takes the level to edit.</param>
    /// <exception cref="ConflictException">The person only looks and another version is published by now.</exception>
    public async Task<DashboardContent> ContentAsync(Person person, long workspace, long id, string? version = null, CancellationToken cancel = default)
    {
        var view = await OpenAsync(person, workspace, id, cancel: cancel);
        var reading = await ReadingAsync(person, view, cancel);
        if (string.IsNullOrEmpty(version) && view.Published is null || version == Draft)
        {
            return view.Edits ? new DashboardContent(view, (await db.Dashboards.AsNoTracking().SingleAsync(x => x.Id == id, cancel)).Draft, null, reading) : throw new NotFoundException();
        }

        var number = string.IsNullOrEmpty(version) ? view.Published!.Value : int.TryParse(version, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var asked) ? asked : throw new NotFoundException();
        return view.Edits || number == view.Published ? new DashboardContent(view, await VersionAsync(id, number, cancel), number, reading) : throw new ConflictException();
    }

    /// <summary>What is published, for somebody without an account. Whoever calls has checked that there is a link, or that mails may go out.</summary>
    internal async Task<DashboardContent> WithoutAccountAsync(long id, long link, LinkRights rights, bool rows, CancellationToken cancel)
    {
        var row = await db.Dashboards.AsNoTracking().Where(x => x.Id == id && x.Published != null).Select(x => new { x.WorkspaceId, x.Name, x.Description, Version = x.Versions.Single(v => v.Number == x.Published) }).SingleOrDefaultAsync(cancel) ?? throw new NotFoundException();
        var (shown, at) = (row.Version.Document, row.Version.PublishedAt);
        var view = new DashboardView(id, row.WorkspaceId, null, WorkspaceLevel.View, row.Name, row.Description, row.Version.Number, at, false, false, 0, 0, at);
        return new DashboardContent(view, shown, row.Version.Number, Reading.OfLink(row.WorkspaceId, link, shown, rights)) { Rows = rows };
    }

    /// <summary>A new dashboard with the content of this one, as a draft.</summary>
    /// <param name="name">How the copy is called.</param>
    public async Task<long> DuplicateAsync(Person person, long workspace, long id, Func<string, string> name, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(name);
        var (row, _) = await FindAsync(person, workspace, id, cancel);
        var called = name(row.Name);
        return await CreateAsync(person, workspace, new DashboardForm(called.Length > Limits.Name ? called[..Limits.Name] : called, row.Description, 0), row.Draft, cancel);
    }

    public async Task DeleteAsync(Person person, long workspace, long id, CancellationToken cancel = default)
    {
        _ = (await OpenAsync(person, workspace, id, WorkspaceLevel.Edit, cancel)).Owns ? id : throw new ForbiddenException();
        await db.Dashboards.Where(x => x.Id == id).ExecuteDeleteAsync(cancel);
    }

    /// <summary>Marks a dashboard for the person, or takes the mark away.</summary>
    public async Task FavouriteAsync(Person person, long workspace, long id, bool on, CancellationToken cancel = default)
    {
        await OpenAsync(person, workspace, id, cancel: cancel);
        if (on)
        {
            await db.Database.ExecuteSqlAsync($"insert into \"DashboardFavourite\" (\"AccountId\", \"DashboardId\") values ({person.Id}, {id}) on conflict do nothing", cancel);
        }
        else
        {
            await db.DashboardFavourites.Where(x => x.AccountId == person.Id && x.DashboardId == id).ExecuteDeleteAsync(cancel);
        }
    }

    /// <summary>Takes a picture in when it really is one.</summary>
    /// <param name="id">The dashboard it is meant for.</param>
    public async Task<long> AddImageAsync(Person person, long workspace, long id, string? name, Stream stream, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        await OpenAsync(person, workspace, id, WorkspaceLevel.Edit, cancel);
        using var bytes = new MemoryStream();
        var part = new byte[81_920];
        while (await stream.ReadAsync(part, cancel) is > 0 and var read)
        {
            await bytes.WriteAsync(part.AsMemory(0, read), cancel);
            if (bytes.Length > LargestImage)
            {
                throw new RuleException("Dashboard.ImageSize", "Image", LargestImage / 1024 / 1024);
            }
        }

        var type = ImageType.Of(bytes.GetBuffer().AsSpan(0, (int)bytes.Length)) ?? throw new RuleException("Dashboard.ImageKind", "Image");
        if (await db.DashboardImages.CountAsync(x => x.WorkspaceId == workspace, cancel) >= MostImages)
        {
            throw new RuleException("Dashboard.TooManyImages", "Image", MostImages);
        }

        name = Path.GetFileName(name ?? "").Trim();
        var row = new DashboardImage { WorkspaceId = workspace, AccountId = person.Id, Name = name.Length > Limits.Name ? name[..Limits.Name] : name, Type = type, Bytes = bytes.ToArray() };
        db.DashboardImages.Add(row);
        await db.SaveChangesAsync(cancel);
        return row.Id;
    }

    /// <summary>The picture a tile shows, for those who may see the tile.</summary>
    public async Task<(byte[] Bytes, string Type)> ImageAsync(Person person, long workspace, long id, string? version, string? tile, CancellationToken cancel = default) => await ImageAsync(await ContentAsync(person, workspace, id, version, cancel), tile, cancel);

    /// <param name="content">Whoever hands it over has checked the access.</param>
    public async Task<(byte[] Bytes, string Type)> ImageAsync(DashboardContent content, string? tile, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        return await ImageAsync(content.Dashboard.Workspace, content.Document.Tiles.FirstOrDefault(x => x.Id == tile && x.Kind == TileKind.Image)?.Image ?? throw new NotFoundException(), cancel);
    }

    /// <summary>A picture that is not in a stored tile yet, for the editor.</summary>
    public async Task<(byte[] Bytes, string Type)> ImageAsync(Person person, long workspace, long id, long image, CancellationToken cancel = default)
    {
        var view = await OpenAsync(person, workspace, id, WorkspaceLevel.Edit, cancel);
        return view.Owns || (await ImagesOfAsync(person, id, cancel)).Contains(image) ? await ImageAsync(workspace, image, cancel) : throw new NotFoundException();
    }

    /// <summary>The pictures somebody may put into this dashboard who does not edit the workspace: those it has or had, and their own.</summary>
    private async Task<IReadOnlySet<long>> ImagesOfAsync(Person person, long id, CancellationToken cancel)
    {
        var documents = await db.DashboardVersions.AsNoTracking().Where(x => x.DashboardId == id).Select(x => x.Document).ToListAsync(cancel);
        documents.Add((await db.Dashboards.AsNoTracking().SingleAsync(x => x.Id == id, cancel)).Draft);
        return documents.SelectMany(x => x.Tiles).Select(x => x.Image ?? 0).Concat(await db.DashboardImages.Where(x => x.AccountId == person.Id).Select(x => x.Id).ToListAsync(cancel)).ToHashSet();
    }

    /// <summary>The name of the first dashboard or alarm that needs one of these columns or measures, a dashboard in its draft or in a published version. Null: none. One that is limited to named people keeps its name to itself.</summary>
    internal static async Task<string?> UserOfAsync(MatBiDbContext db, long workspace, IReadOnlyCollection<long> columns, IReadOnlyCollection<long> measures, CancellationToken cancel)
    {
        var rows = await db.Dashboards.AsNoTracking().Where(x => x.WorkspaceId == workspace).OrderBy(x => x.Name)
            .Select(x => new { Name = x.Limited ? "•••" : x.Name, x.Draft, Published = x.Versions.Where(v => v.Number == x.Published).Select(v => v.Document).FirstOrDefault() }).ToListAsync(cancel);
        return rows.FirstOrDefault(x => Uses(x.Draft) || x.Published is { } document && Uses(document))?.Name ?? await Alarms.AlarmService.UserOfAsync(db, workspace, columns, measures, cancel);

        bool Uses(DashboardDocument document) => document.Columns().Any(columns.Contains) || document.Measures().Any(measures.Contains);
    }

    /// <summary>Deletes pictures no dashboard shows any more. A new one has a day to find its place.</summary>
    internal static Task<int> CleanImagesAsync(MatBiDbContext db, DateTime before, CancellationToken cancel) => db.Database.ExecuteSqlAsync($"""
        delete from "DashboardImage" i where i."CreateDate" < {before}
          and not exists (select 1 from "Dashboard" d where d."WorkspaceId" = i."WorkspaceId" and jsonb_path_exists(d."Draft", '$.pages[*].tiles[*] ? (@.image == $id)', jsonb_build_object('id', i."Id")))
          and not exists (select 1 from "DashboardVersion" v join "Dashboard" d on d."Id" = v."DashboardId" where d."WorkspaceId" = i."WorkspaceId" and jsonb_path_exists(v."Document", '$.pages[*].tiles[*] ? (@.image == $id)', jsonb_build_object('id', i."Id")))
        """, cancel);

    private static bool Same(DashboardDocument a, DashboardDocument b) => JsonSerializer.Serialize(a, DashboardDocument.Json) == JsonSerializer.Serialize(b, DashboardDocument.Json);

    /// <summary>Puts the document into the draft. Saving fails when the revision is no longer the one in the database.</summary>
    /// <exception cref="RuleException">Somebody who has only this dashboard asks for something it never had.</exception>
    private async Task NextAsync(Person person, DashboardView view, Dashboard row, DashboardDocument document, int revision, CancellationToken cancel)
    {
        if (view.Place is null)
        {
            row.Offer ??= DashboardOffer.Of(row.Draft); // from now on the draft no longer says what the workspace has put in
            if (!(await ReadingAsync(person, view, cancel)).Only!.Holds(document))
            {
                throw new RuleException("Dashboard.NotOffered");
            }
        }
        else
        {
            row.Offer = null;
        }

        if (!view.Owns && document.Tiles.Any(x => x.Image is not null))
        {
            var images = await ImagesOfAsync(person, view.Id, cancel);
            _ = document.Tiles.All(x => x.Image is not { } image || images.Contains(image)) ? 0 : throw new RuleException("Dashboard.NotOffered");
        }

        db.Entry(row).Property(x => x.Revision).OriginalValue = revision;
        (row.Draft, row.Revision) = (document, revision + 1);
    }

    /// <summary>With which rights the numbers are read: those the person has in the workspace. Without one there is only what the dashboard holds: for those who look what is published, for those who edit also what the workspace has put into the draft.</summary>
    private async Task<Reading> ReadingAsync(Person person, DashboardView view, CancellationToken cancel)
    {
        if (view.Place is { } place)
        {
            return Reading.Of(person, view.Workspace, place.Level);
        }

        var row = await db.Dashboards.AsNoTracking().Where(x => x.Id == view.Id).Select(x => new { x.Draft, x.Offer, Shown = x.Versions.Where(v => v.Number == x.Published).Select(v => v.Document).FirstOrDefault() }).SingleAsync(cancel);
        var offer = row.Shown is null ? DashboardOffer.Of() : DashboardOffer.Of(row.Shown);
        return new Reading(view.Workspace, null, person.Id) { Only = view.Edits ? offer.With(row.Offer ?? DashboardOffer.Of(row.Draft)) : offer };
    }

    private async Task<DashboardDocument> VersionAsync(long id, int number, CancellationToken cancel) =>
        (await db.DashboardVersions.AsNoTracking().SingleOrDefaultAsync(x => x.DashboardId == id && x.Number == number, cancel) ?? throw new NotFoundException()).Document;

    private async Task<(byte[] Bytes, string Type)> ImageAsync(long workspace, long image, CancellationToken cancel)
    {
        var row = await db.DashboardImages.AsNoTracking().SingleOrDefaultAsync(x => x.Id == image && x.WorkspaceId == workspace, cancel) ?? throw new NotFoundException();
        return (row.Bytes, row.Type);
    }

    /// <summary>The row to change, for those who may edit the dashboard.</summary>
    private async Task<(Dashboard Row, DashboardView View)> FindAsync(Person person, long workspace, long id, CancellationToken cancel)
    {
        var view = await OpenAsync(person, workspace, id, WorkspaceLevel.Edit, cancel);
        return (await db.Dashboards.SingleOrDefaultAsync(x => x.Id == id && x.WorkspaceId == workspace, cancel) ?? throw new NotFoundException(), view);
    }

    /// <summary>The dashboards the person may see, with what they may do. This is the only place that decides it.</summary>
    /// <param name="places">The workspaces the person may see. A dashboard of another one is only found when it has a line for the person.</param>
    private async Task<IReadOnlyList<DashboardView>> ViewAsync(Person person, IReadOnlyList<WorkspaceView> places, Expression<Func<Dashboard, bool>> which, bool sketch, CancellationToken cancel)
    {
        var (seen, edited, managed) = (At(WorkspaceLevel.View), At(WorkspaceLevel.Edit), At(WorkspaceLevel.Manage));
        var lines = db.DashboardAccess.Where(x => x.AccountId == person.Id || x.Group!.Members.Any(y => y.AccountId == person.Id));
        var editing = lines.Where(x => x.Level >= WorkspaceLevel.Edit);
        var rows = await db.Dashboards.AsNoTracking().Where(which)
            .Where(x => managed.Contains(x.WorkspaceId) || !x.Limited && seen.Contains(x.WorkspaceId) || lines.Any(y => y.DashboardId == x.Id))
            .Where(x => x.Published != null || managed.Contains(x.WorkspaceId) || !x.Limited && edited.Contains(x.WorkspaceId) || editing.Any(y => y.DashboardId == x.Id)).Select(x => new
        {
            x.Id, x.WorkspaceId, x.Name, x.Description, x.Published, x.PublishedRevision, x.Revision, x.Version, x.UpdateDate, x.Limited, Line = lines.Where(y => y.DashboardId == x.Id).Max(y => (WorkspaceLevel?)y.Level), Favourite = x.Favourites.Any(y => y.AccountId == person.Id),
            At = x.Versions.Where(v => v.Number == x.Published).Select(v => (DateTime?)v.PublishedAt).FirstOrDefault(),
            Draft = sketch && x.Published == null ? x.Draft : null, Shown = sketch ? x.Versions.Where(v => v.Number == x.Published).Select(v => v.Document).FirstOrDefault() : null,
        }).ToListAsync(cancel);
        return [.. rows.Select(x =>
        {
            var place = places.FirstOrDefault(y => y.Id == x.WorkspaceId);
            var level = (WorkspaceLevel)Math.Max((int)(x.Line ?? 0), place is null || x.Limited && place.Level < WorkspaceLevel.Manage ? 0 : (int)place.Level);
            var edits = level >= WorkspaceLevel.Edit;
            return new DashboardView(x.Id, x.WorkspaceId, place, level, x.Name, x.Description, x.Published, x.At, edits && x.Published != null && x.Revision != x.PublishedRevision, x.Favourite, edits ? x.Revision : 0, x.Version, edits ? x.UpdateDate : x.At!.Value) { Limited = x.Limited, Sketch = (x.Shown ?? x.Draft)?.Pages[0].Tiles ?? [] };
        }).OrderByDescending(x => x.Favourite).ThenBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(x => x.Id)];

        List<long> At(WorkspaceLevel least) => [.. places.Where(x => x.Level >= least).Select(x => x.Id)];
    }

    private static void Fill(Dashboard row, DashboardForm form)
    {
        row.Name = AccountService.ReadName(form.Name, most: Limits.Name);
        row.Description = AccountService.ReadText(form.Description, "Description", Limits.Description);
    }
}

/// <summary>Tells a picture by its first bytes. SVG is not one of them: it can hold programs.</summary>
internal static class ImageType
{
    public static string? Of(ReadOnlySpan<byte> bytes) =>
        bytes.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]) ? "image/png"
        : bytes.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]) ? "image/jpeg"
        : bytes.StartsWith("GIF87a"u8) || bytes.StartsWith("GIF89a"u8) ? "image/gif"
        : bytes.Length > 12 && bytes.StartsWith("RIFF"u8) && bytes[8..].StartsWith("WEBP"u8) ? "image/webp"
        : null;
}
