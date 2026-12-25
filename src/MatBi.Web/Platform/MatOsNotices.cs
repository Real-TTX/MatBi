using MatBi.Infrastructure.Notices;
using MatPlatform;

namespace MatBi.Web.Platform;

/// <summary>The notification centre of MatOS (the capability <c>notify</c>): <c>MATOS_NOTIFY_URL</c> and <c>MATOS_NOTIFY_TOKEN</c>, set by MatOS.</summary>
public sealed class MatOsNotices(MatBindings bindings) : INoticeTargets
{
    public async Task<NoticeTarget?> FindAsync(CancellationToken cancel)
    {
        var binding = await bindings.GetAsync(MatCapabilities.Notify, cancel);
        return Uri.TryCreate(binding?["url"], UriKind.Absolute, out var url) && url.Scheme is "http" or "https" && binding?["token"] is { Length: > 0 } token ? new NoticeTarget(url, token) : null;
    }
}
