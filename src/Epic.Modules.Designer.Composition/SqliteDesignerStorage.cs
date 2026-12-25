using Epic.Designer.Contracts;
using Epic.Designer.Data.Remote;
using Epic.Designer.Data.Sql;
using Epic.Infra.Hosted.Addressing;
using Epic.Infra.Hosted.Http;
using Epic.Requests;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Epic.Modules.Designer.Composition;

/// <summary>
/// Keeps the Designer models of this installation in its SQLite database, and on a PC that is connected to a host
/// also reaches the models of that host.
/// </summary>
/// <param name="databasePath">The absolute path of the database, which the program resolved at start.</param>
/// <param name="hosted">The host the installation is connected to, or <see langword="null"/> for a PC on its own.</param>
internal sealed class SqliteDesignerStorage(string databasePath, HostSettings? hosted) : IDesignerStorageProvider
{
    /// <inheritdoc/>
    /// <remarks>An installation on a PC has the provider connections, tokens and Git checkouts of that PC.</remarks>
    public DesignerStoragePorts Ports => DesignerStoragePorts.Providers;

    /// <inheritdoc/>
    /// <remarks>
    /// A PC with a host is connected: its database keeps the local models and the host keeps the connected ones. A PC
    /// without one is standalone, and its database is the only storage of the models.
    /// </remarks>
    public InstallationKind Kind => hosted is null ? InstallationKind.Standalone : InstallationKind.Connected;

    /// <inheritdoc/>
    /// <remarks>
    /// The reads of the host are registered under the key of the connected storage, next to the local services, over
    /// the same signed-in connection as Index and Backlog. The read tools reach them when a call names the connected
    /// storage. A change of a model is made in the database of this PC. Git sources, evidence and work-item links go to
    /// the host when a call names it.
    /// </remarks>
    public void ConfigureServices(IServiceCollection services)
    {
        services.AddDesignerPersistence(databasePath);
        if (hosted is not null)
        {
            services.AddHostConnection(hosted);
            services.AddRemoteDesignerServices();
            services.AddSingleton(new HostSourceText(hosted.SourceTextAllowed, hosted.SourceTextInstruction ?? HostSourceText.Off.Instruction));
        }
    }

    /// <inheritdoc/>
    /// <remarks>
    /// A database whose schema was not provisioned stops the start, before a tool can fail on it. The host is not
    /// asked: a PC starts while its host is offline.
    /// </remarks>
    public ValueTask InitializeAsync(IServiceProvider services, CancellationToken cancellationToken) =>
        DesignerPersistence.VerifySchemaAsync(databasePath, services.GetService<ILogger<DesignerModule>>(), cancellationToken);
}
