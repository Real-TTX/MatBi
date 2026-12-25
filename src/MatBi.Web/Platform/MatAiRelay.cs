using MatBi.Infrastructure.Ai;
using MatPlatform;

namespace MatBi.Web.Platform;

/// <summary>The relay MatAi (the capability <c>ai.openai</c>), connected by MatOS or by <c>MATAI_URL</c>, <c>MATAI_KEY</c> and <c>MATAI_MODEL</c>.</summary>
public sealed class MatAiRelay(MatBindings bindings) : IAiRelay
{
    public async Task<AiEndpoint?> FindAsync(CancellationToken cancel)
    {
        var binding = await bindings.GetAsync(MatCapabilities.AiOpenAi, cancel);
        return binding is { ServerUrl: { } url, Key: { } key } ? new AiEndpoint("MatAi", url.TrimEnd('/'), key, binding["model"] ?? "default") : null;
    }
}
