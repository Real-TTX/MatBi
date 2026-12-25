using System.Text.Json;
using MatBi.Core;
using MatBi.Core.Accounts;
using MatBi.Core.Data;
using MatBi.Core.Rights;
using MatBi.Infrastructure.Accounts;
using MatBi.Infrastructure.Data;
using MatBi.Infrastructure.Loading;
using MatBi.Infrastructure.Workspaces;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBi.Infrastructure.Sources;

/// <summary>The connection of a person with their MatDrive, without its password.</summary>
public sealed record DriveAccount(long Id, string Address, string Email, string Name, DateTime Since);

/// <param name="IsData">A file MatBi can make a table of.</param>
public sealed record DriveEntry(long Id, string Name, bool IsFolder, bool IsData, long Size, DateTime ChangedAt);

/// <summary>A folder of the drive, as the pages show it where one is chosen.</summary>
/// <param name="Id">Null: the drive itself.</param>
/// <param name="Above">The folders on the way to it, the top one first.</param>
/// <param name="Cut">There is more in it than is shown.</param>
public sealed record DriveFolder(long? Id, string Name, string Path, IReadOnlyList<(long Id, string Name)> Above, IReadOnlyList<DriveEntry> Entries, bool Cut)
{
    /// <summary>The files in it can be loaded as one table.</summary>
    public bool HasData => Entries.Any(x => x.IsData);
}

/// <summary>
/// MatDrive: every person connects their own, with an approval over there and without a password. What somebody chooses is read and written with the rights
/// they have in MatDrive; nobody else can look around in it here.
/// </summary>
public sealed class DriveService(MatBiDbContext db, WorkspaceService workspaces, IDataProtectionProvider protection, IServiceProvider services)
{
    private readonly DriveClient _drive = services.GetRequiredService<DriveClient>();
    private readonly ITimeLimitedDataProtector _seal = protection.CreateProtector("MatBi.DriveRequest").ToTimeLimitedDataProtector();

    private sealed record Ticket(long Person, string Address, string Code);

    public async Task<DriveAccount?> AccountAsync(Person person, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(person);
        return await db.DriveLinks.AsNoTracking().Where(x => x.AccountId == person.Id).Select(x => new DriveAccount(x.Id, x.Address, x.Email, x.Name, x.UpdateDate)).SingleOrDefaultAsync(cancel);
    }

    /// <summary>The address others here use already, so that nobody has to look it up.</summary>
    public async Task<string?> UsualAddressAsync(CancellationToken cancel = default) =>
        await db.DriveLinks.GroupBy(x => x.Address).OrderByDescending(x => x.Count()).ThenBy(x => x.Key).Select(x => x.Key).FirstOrDefaultAsync(cancel);

    /// <summary>Asks a MatDrive for approval.</summary>
    /// <param name="here">How this MatBi is called over there, its host.</param>
    public async Task<AppRequest> AskAsync(Person person, string? address, string here, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(person);
        ArgumentNullException.ThrowIfNull(here);
        var place = new DrivePlace(MatAppClient.Address(address));
        return await DataSourceService.TryAsync(async limit =>
        {
            await _drive.CheckAsync(place, limit);
            // MatDrive keeps one password per name of a device, so the name has to differ from person to person, also when its end is cut off
            var start = await _drive.StartAsync(place, FormattableString.Invariant($"{(here.Length > 40 ? here[..40] : here)} #{person.Id}"), limit);
            return new AppRequest(_seal.Protect(JsonSerializer.Serialize(new Ticket(person.Id, place.Address, start.DeviceCode)), TimeSpan.FromSeconds(start.ExpiresIn)), DriveClient.Name, start.UserCode, start.VerificationUrl, start.Interval);
        }, cancel);
    }

    /// <summary>Looks whether the person has approved. Then the connection is made, or the one there is gets the new password.</summary>
    public async Task<AppApproval> ConnectAsync(Person person, string? sealedTicket, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(person);
        if (Open(sealedTicket) is not { } ticket || ticket.Person != person.Id)
        {
            return AppApproval.Gone;
        }

        var (state, grant) = await DataSourceService.TryAsync(limit => _drive.PollAsync(new DrivePlace(ticket.Address), ticket.Code, limit), cancel);
        if (state != ApprovalState.Granted)
        {
            return state switch { ApprovalState.Waiting => AppApproval.Waiting, ApprovalState.Denied => AppApproval.Denied, _ => AppApproval.Gone };
        }

        var link = await db.DriveLinks.SingleOrDefaultAsync(x => x.AccountId == person.Id, cancel);
        if (link is not null && (link.Address != ticket.Address || !link.Email.Equals(grant!.Email, StringComparison.OrdinalIgnoreCase)))
        {
            db.DriveLinks.Remove(link); // another drive: a number would name another file there
            await db.SaveAsync(cancel);
            link = null;
        }

        if (link is null)
        {
            db.DriveLinks.Add(link = new DriveLink { AccountId = person.Id, Address = ticket.Address });
        }

        (link.Email, link.Name, link.ProtectedSecret) = (grant!.Email!, string.IsNullOrWhiteSpace(grant.Name) ? grant.Email! : grant.Name.Length > Limits.Email ? grant.Name[..Limits.Email] : grant.Name, _drive.Protect(grant.AppPassword!));
        await db.SaveAsync(cancel);
        return AppApproval.Connected;
    }

    /// <summary>Ends the connection. What was read through it stays; nothing new comes and goes.</summary>
    public Task LeaveAsync(Person person, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(person);
        return db.DriveLinks.Where(x => x.AccountId == person.Id).ExecuteDeleteAsync(cancel);
    }

    /// <summary>What lies in a folder of the person's own drive.</summary>
    /// <param name="folder">Null: the drive itself.</param>
    /// <exception cref="RuleException">The person has not connected a drive, or MatDrive said no.</exception>
    public async Task<DriveFolder> LookAsync(Person person, long? folder, CancellationToken cancel = default)
    {
        var place = await _drive.PlaceAsync((await AccountAsync(person, cancel))?.Id, cancel);
        var here = await DataSourceService.TryAsync(limit => _drive.ListAsync(place, folder, 0, limit), cancel);
        var above = (here.Ancestors ?? []).Where(x => x.Id != folder).Select(x => (x.Id, x.Name)).ToList();
        return new DriveFolder(here.Folder?.Id, here.Folder?.Name ?? DriveClient.Name, here.Folder?.Path ?? "/", above,
            [.. (here.Items ?? []).Where(x => !x.IsTrashed).Select(x => new DriveEntry(x.Id, x.Name, x.IsFolder, x.IsData, x.Size, x.ModifiedAt.UtcDateTime))], here.Total > (here.Items?.Count ?? 0));
    }

    /// <summary>Makes a file or a folder of the person's own drive a source, or lets a source read that one from now on.</summary>
    /// <param name="source">0 for a new one.</param>
    /// <param name="item">Null together with <paramref name="folder"/>: the drive itself.</param>
    /// <returns>The number of the source.</returns>
    public async Task<long> ChooseAsync(Person person, long workspace, long source, long? item, bool folder, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(person);
        await workspaces.OpenAsync(person, workspace, WorkspaceLevel.Edit, cancel);
        var row = source == 0 ? null : await db.DataSources.SingleOrDefaultAsync(x => x.WorkspaceId == workspace && x.Id == source && x.Kind == SourceKind.Drive, cancel) ?? throw new NotFoundException();
        var account = await AccountAsync(person, cancel);
        var place = await _drive.PlaceAsync(account?.Id, cancel);
        var found = await DataSourceService.TryAsync(async limit =>
        {
            if (folder)
            {
                await DriveRows.FilesAsync(_drive, place, item, limit);
                return item is { } id ? await _drive.ItemAsync(place, id, limit) : null;
            }

            return await _drive.ItemAsync(place, item ?? 0, limit) is { IsData: true } file ? file : throw new RuleException("Rule.FileKind");
        }, cancel);
        if (row is null)
        {
            var name = found is null ? DriveClient.Name : folder ? found.Name : Path.GetFileNameWithoutExtension(found.Name);
            db.DataSources.Add(row = new DataSource { WorkspaceId = workspace, Kind = SourceKind.Drive, Name = name.Trim() is { Length: > 0 } some ? some.Length > Limits.Name ? some[..Limits.Name] : some : DriveClient.Name });
        }

        row.DriveLinkId = account!.Id;
        row.Settings = new SourceSettings { DriveItem = found?.Id, DriveFolder = folder, FileName = found?.Path ?? "/", Account = account.Name, Language = row.Settings.Language ?? person.Language };
        await db.SaveAsync(cancel);
        return row.Id;
    }

    /// <summary>Puts a file into a folder of the person's own drive.</summary>
    /// <returns>Its path over there. A name that is taken gets a number.</returns>
    public async Task<string> StoreAsync(Person person, long? folder, string name, byte[] bytes, CancellationToken cancel = default)
    {
        var place = await _drive.PlaceAsync((await AccountAsync(person, cancel))?.Id, cancel);
        return (await DataSourceService.TryAsync(limit => _drive.UploadAsync(place, folder, name, bytes, limit), cancel)).Path;
    }

    private Ticket? Open(string? ticket)
    {
        try
        {
            return string.IsNullOrEmpty(ticket) ? null : JsonSerializer.Deserialize<Ticket>(_seal.Unprotect(ticket));
        }
        catch (System.Security.Cryptography.CryptographicException)
        {
            return null;
        }
    }
}
