using Epic.Database.Migrations;
using Epic.Designer;
using Epic.Designer.Contracts;
using Epic.Designer.Data.Sql;
using Epic.Mcp;
using Epic.Modules.Designer;
using Epic.Modules.Designer.Composition;
using Epic.Modules.Designer.Reading;
using Epic.Modules.Designer.Requests;
using Epic.Requests;
using Epic.Workspace;
using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Sql;
using Microsoft.Extensions.DependencyInjection;
using WorkspaceModel = Epic.Workspace.Domain.Workspace;

namespace Epic.ContractTests.DesignerReading;

/// <summary>
/// Composes the Designer module of a PC on a migrated database with one registered workspace, and builds the read
/// tools and the tools they replace over its real services.
/// </summary>
/// <param name="directory">The directory that holds the database.</param>
/// <param name="services">The services of the composition.</param>
internal sealed class DesignerReadingFixture(TemporaryDirectory directory, ServiceProvider services) : IAsyncDisposable
{
    /// <summary>
    /// The workspace the fixture registers.
    /// </summary>
    internal static readonly Guid Workspace = new("20000000-0000-0000-0000-000000000020");

    internal IDesignerDefinitions Definitions => services.GetRequiredService<IDesignerDefinitions>();

    internal IDesignerProcesses Processes => services.GetRequiredService<IDesignerProcesses>();

    internal IDesignerRequirements Requirements => services.GetRequiredService<IDesignerRequirements>();

    internal IDesignerTraces Traces => services.GetRequiredService<IDesignerTraces>();

    /// <summary>
    /// Builds the read tools as the module would for one call.
    /// </summary>
    /// <param name="authorization">The permissions of the caller.</param>
    /// <param name="kind">The kind of installation.</param>
    /// <param name="traces">False for an installation without the provider ports, which reads a requirement without its trace.</param>
    /// <returns>The read tools.</returns>
    internal DesignerReadTools ReadTools(ICapabilityAuthorization authorization, InstallationKind kind = InstallationKind.Standalone,
        bool traces = true) =>
        new(new DesignerStorages(new DesignerReads(Definitions, Processes, Requirements, traces ? Traces : null,
                new DesignerChangeContracts(new(DesignerRequestCatalog.Create(kind), DesignerToolPolicy.Invocation, NoRecords.Instance))), connected: null),
            new DesignerInstallation(kind), authorization);

    // The read tools record no request.
    private sealed class NoRecords : IRequestRecorder
    {
        internal static readonly NoRecords Instance = new();

        public void Record(RequestRecord record)
        {
        }
    }

    internal DesignerDefinitionTools DefinitionTools(ICapabilityAuthorization authorization) => new(Definitions, Models, authorization);

    internal DesignerProcessTools ProcessTools(ICapabilityAuthorization authorization) => new(Processes, Models, authorization);

    // The models of a PC on its own, as the module composes them.
    private DesignerModelStorages Models => DesignerModelStorages.Compose(services, InstallationKind.Standalone);

    internal DesignerRequirementTools RequirementTools(ICapabilityAuthorization authorization) => new(Requirements, authorization);

    internal DesignerTraceTools TraceTools(ICapabilityAuthorization authorization) =>
        new(new DesignerEvidenceStorages(new(services, key: null), connected: null, named: false), authorization);

    internal static async Task<DesignerReadingFixture> CreateAsync(CancellationToken cancellationToken)
    {
        var directory = new TemporaryDirectory();
        ServiceProvider? provider = null;
        try
        {
            string file = Path.Combine(directory.Path, "designer.db");
            await EpicDatabaseMigrator.ApplyAsync(file, cancellationToken);
            await DesignerPersistence.VerifySchemaAsync(file, null, cancellationToken);
            var registrations = new ServiceCollection();
            registrations.AddLogging();
            registrations.AddWorkspacePersistence(file, WorkspaceAccess.Only(Workspace));
            registrations.AddSingleton<IHostedGitSourceReader, UnreachedGitSource>();
            LocalDesignerModule.Create(file).ConfigureServices(registrations);
            provider = registrations.BuildServiceProvider();
            var workspace = new WorkspaceModel(Workspace, WorkspaceCatalogScope.OrganizationId, "designer-reading", "Designer reading");
            if (!provider.GetRequiredService<IWorkspaceRegistrationStorageService>()
                .TryRegister(workspace, new Dictionary<Guid, (string Path, string? ShortName)>(), cancellationToken))
            {
                throw new InvalidOperationException("The fixture could not register its workspace.");
            }

            return new(directory, provider);
        }
        catch
        {
            if (provider is not null)
            {
                await provider.DisposeAsync();
            }

            directory.Dispose();
            throw;
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await services.DisposeAsync();
        directory.Dispose();
    }
}
