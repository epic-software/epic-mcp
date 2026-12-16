using Epic.Designer.Data.Sql;
using Epic.Requests;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Epic.Modules.Designer.Composition;

/// <summary>
/// Keeps the Designer models of this installation in its SQLite database.
/// </summary>
/// <param name="databasePath">The absolute path of the database, which the program resolved at start.</param>
internal sealed class SqliteDesignerStorage(string databasePath) : IDesignerStorageProvider
{
    /// <inheritdoc/>
    /// <remarks>An installation on a PC has the provider connections, tokens and Git checkouts of that PC.</remarks>
    public DesignerStoragePorts Ports => DesignerStoragePorts.Providers;

    /// <inheritdoc/>
    /// <remarks>The database on the PC is the only storage of the models.</remarks>
    public InstallationKind Kind => InstallationKind.Standalone;

    /// <inheritdoc/>
    public void ConfigureServices(IServiceCollection services) => services.AddDesignerPersistence(databasePath);

    /// <inheritdoc/>
    /// <remarks>A database whose schema was not provisioned stops the start, before a tool can fail on it.</remarks>
    public ValueTask InitializeAsync(IServiceProvider services, CancellationToken cancellationToken) =>
        DesignerPersistence.VerifySchemaAsync(databasePath, services.GetService<ILogger<DesignerModule>>(), cancellationToken);
}
