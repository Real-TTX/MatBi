using MatBi.Core.Accounts;
using MatBi.Infrastructure.Sources;

namespace MatBi.Web.Infrastructure;

/// <summary>A folder of the person's own MatDrive to look around in (<c>_DriveFolder</c>).</summary>
/// <param name="Folder">Null: it could not be read, the page says why.</param>
/// <param name="Connected">Whether the person has a MatDrive here at all.</param>
/// <param name="Own">The address of the page, to come back to.</param>
/// <param name="At">The address of the page for another folder.</param>
/// <param name="Files">Whether a file can be chosen. Else they only show what lies there.</param>
public sealed record DrivePicker(DriveFolder? Folder, bool Connected, string Own, Func<long?, string> At, bool Files)
{
    public string Connect => "/account/drive?" + (Connected ? "renew=true&" : "") + "back=" + Uri.EscapeDataString(Own);

    /// <summary>Reads a folder for a page. What goes wrong is said by <paramref name="problem"/>.</summary>
    public static async Task<DrivePicker> ReadAsync(DriveService drives, Person person, long? folder, bool files, Func<long?, string> at, Action<RuleException> problem, CancellationToken cancel)
    {
        ArgumentNullException.ThrowIfNull(drives);
        ArgumentNullException.ThrowIfNull(at);
        ArgumentNullException.ThrowIfNull(problem);
        if (await drives.AccountAsync(person, cancel) is null)
        {
            return new DrivePicker(null, false, at(folder), at, files);
        }

        try
        {
            return new DrivePicker(await drives.LookAsync(person, folder, cancel), true, at(folder), at, files);
        }
        catch (RuleException ex)
        {
            problem(ex);
            return new DrivePicker(null, true, at(null), at, files);
        }
    }
}
