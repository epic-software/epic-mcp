using Epic.Index.Data.Remote;
using Epic.Index.Data.Remote.Api;
using Epic.Infra.Hosted.Addressing;
using Epic.Infra.Hosted.Http;
using Epic.Infra.Hosted.SignIn;
using Microsoft.Extensions.DependencyInjection;

namespace Epic.Modules.Index.Composition;

/// <summary>
/// Reaches the indexes of the host that this installation is connected to, over the Index API of that host.
/// </summary>
/// <param name="settings">The validated settings of the host.</param>
internal sealed class HostIndexes(HostSettings settings) : IIndexHostProvider
{
    /// <summary>
    /// A path of the Index API on a host. A host answers a request for it without a token by naming how to sign in, so
    /// the sign-in for connected mode starts there.
    /// </summary>
    internal const string SignInPath = IndexApiPaths.Catalog;

    /// <inheritdoc/>
    public string Address { get; } = settings.Address.ToString();

    /// <inheritdoc/>
    public string? PageOrigin { get; } = settings.Address.BrowserOrigin;

    /// <inheritdoc/>
    public IDisposable BeginOperation() => SignInScope.Begin();

    /// <inheritdoc/>
    public string? SignedInAs => SignInScope.SentAs;

    /// <inheritdoc/>
    public void ConfigureServices(IServiceCollection services)
    {
        services.AddHostConnection(settings);
        services.AddIndexDataRemote();
    }
}
