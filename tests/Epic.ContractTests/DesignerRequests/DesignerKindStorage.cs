using Epic.Designer.Data.Sql;
using Epic.Modules.Designer;
using Epic.Requests;
using Microsoft.Extensions.DependencyInjection;

namespace Epic.ContractTests.DesignerRequests;

/// <summary>
/// Keeps the Designer models in the SQLite database of a test and declares the installation as another kind, without
/// the provider ports, as a host would compose it.
/// </summary>
/// <param name="file">The path of the database.</param>
/// <param name="kind">The kind of installation it declares.</param>
/// <param name="ports">What it serves next to the models. Nothing, unless a test asks for the recorded evidence.</param>
internal sealed class DesignerKindStorage(string file, InstallationKind kind, DesignerStoragePorts ports = DesignerStoragePorts.None)
    : IDesignerStorageProvider
{
    /// <inheritdoc/>
    public DesignerStoragePorts Ports => ports;

    /// <inheritdoc/>
    public InstallationKind Kind => kind;

    /// <inheritdoc/>
    public void ConfigureServices(IServiceCollection services) => services.AddDesignerPersistence(file);

    /// <inheritdoc/>
    public ValueTask InitializeAsync(IServiceProvider services, CancellationToken cancellationToken) => ValueTask.CompletedTask;
}
