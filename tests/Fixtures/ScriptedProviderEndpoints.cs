using Epic.Providers.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Epic.Testing;

/// <summary>
/// Keeps composed provider tests offline, including an unexpected call through the other provider.
/// </summary>
internal static class ScriptedProviderEndpoints
{
    /// <summary>
    /// Installs a primary handler for the selected provider and refuses to build the other pipeline.
    /// </summary>
    internal static void UseScriptedProvider(this IServiceCollection services, ProviderEndpoint selected,
        Func<HttpMessageHandler> createHandler)
    {
        foreach (ProviderEndpoint endpoint in Enum.GetValues<ProviderEndpoint>())
        {
            services.AddKeyedSingleton<Func<HttpMessageHandler>>(endpoint, (_, _) =>
                endpoint == selected ? createHandler : throw new InvalidOperationException($"Unexpected provider pipeline: {endpoint}."));
        }
    }
}
