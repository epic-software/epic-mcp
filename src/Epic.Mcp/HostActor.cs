using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Epic.Mcp;

/// <summary>
/// Supplies the host-selected attribution used for human decisions and assessments.
/// </summary>
public interface IHostActor
{
    /// <summary>
    /// Supplies the nonblank attributable account name selected by the host.
    /// </summary>
    string Name { get; }
}

/// <summary>
/// Gives independently composed modules the same default host attribution.
/// </summary>
public static class HostActorRegistration
{
    /// <summary>
    /// Uses the process account unless the host already registered an explicit attribution source.
    /// </summary>
    public static void AddHostActor(this IServiceCollection services) =>
        services.TryAddSingleton<IHostActor, ProcessAccountActor>();

    private sealed class ProcessAccountActor : IHostActor
    {
        /// <inheritdoc />
        public string Name => Environment.UserName;
    }
}
