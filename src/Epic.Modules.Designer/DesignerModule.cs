using System.Reflection;
using Epic.Designer;
using Epic.Designer.Contracts;
using Epic.Designer.Requests;
using Epic.Mcp;
using Epic.Modules.Designer.Reading;
using Epic.Modules.Designer.Requests;
using Epic.Modules.Designer.SchemaText;
using Epic.Requests;
using Epic.Workspace.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Epic.Modules.Designer;

/// <summary>
/// Owns Designer's feature registration, the wiring of its adapters and its readiness checks, on the storage that the
/// composing process supplies.
/// </summary>
public sealed class DesignerModule : IMcpModule
{
    /// <summary>
    /// Identifies Designer in host module selection.
    /// </summary>
    public const string ModuleId = "designer";

    private readonly IDesignerStorageProvider _storage;

    /// <summary>
    /// Creates the module on the storage that the process that composes it supplies.
    /// </summary>
    /// <param name="storage">
    /// The storage of the Designer models. The module offers the tools that this installation serves, see
    /// <see cref="IDesignerStorageProvider.Ports"/>.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="storage"/> is <see langword="null"/>.</exception>
    public DesignerModule(IDesignerStorageProvider storage)
    {
        ArgumentNullException.ThrowIfNull(storage);
        _storage = storage;
    }

    /// <inheritdoc />
    public string Id => ModuleId;

    /// <inheritdoc />
    /// <remarks>
    /// <para>
    /// The tools that read by address and take typed requests are features on every kind of installation. A host that
    /// several people share offers those three only: the older tools call the services outside the record of requests
    /// and demand the actions of a workspace on a PC.
    /// </para>
    /// <para>
    /// On a PC the older tools stay. A tool that needs a port the installation does not serve is not a feature of the module.
    /// </para>
    /// </remarks>
    public IReadOnlyCollection<McpFeature> Features => Shared
        ? s_addressed
        : Providers
        ?
        [
            .. s_addressed,
            .. DesignerDefinitionTools.Features,
            .. DesignerProcessTools.Features,
            .. DesignerScenarioCreationTools.Features,
            .. DesignerRequirementTools.Features,
            .. DesignerSourceTools.Features,
            .. DesignerEvidenceTools.Features,
            .. DesignerTraceTools.Features,
            .. DesignerWorkItemTools.Features,
            .. DesignerPrompts.Features
        ]
        :
        [
            .. s_addressed,
            .. DesignerDefinitionTools.Features,
            .. DesignerProcessTools.Features,
            .. DesignerScenarioCreationTools.Features,
            .. DesignerRequirementTools.Features
        ];

    // The tools that every kind of installation offers: the reads by address and the typed requests.
    private static readonly McpFeature[] s_addressed = [.. DesignerReadTools.Features, new("tool", DesignerRequestTools.ChangeName)];

    /// <inheritdoc />
    /// <remarks>Reading starts at the catalogue of a workspace and writing goes through typed requests, on every kind of installation.</remarks>
    public IReadOnlyCollection<ModuleCapability> Capabilities =>
    [
        new(DesignerActions.Read, DesignerReadTools.CatalogName),
        new(DesignerActions.Write, DesignerRequestTools.ChangeName)
    ];

    private const string Opening = "Designer models business processes: contexts, scenarios with flows and steps, ";

    // The instructions of all modules share one budget, so each rule is one short sentence.
    private const string Rules =
        "Start with " + DesignerReadTools.CatalogName + ", follow its addresses with " + DesignerReadTools.ReadName +
        " and change models with " + DesignerRequestTools.ChangeName + " after reading the contract of the request type. " +
        "An edit carries the version of the latest read.";

    /// <summary>
    /// Tells a model of a PC where Designer IDs come from, the rule its edits depend on, and the one step of recording
    /// evidence that no tool description states: the preview of the code comes before the record.
    /// </summary>
    internal const string Instructions =
        Opening + "requirements and Git evidence. " + Rules + " To record evidence, pass the previewId of " +
        DesignerEvidenceTools.GitCodeInspectName + " to " + DesignerEvidenceTools.ImplementationUpdateRecordName + ".";

    /// <summary>
    /// Tells a model of an installation without the provider ports, and of a host that several people share, where
    /// Designer IDs come from and the rule its edits depend on. It names no tool but the three that every kind offers.
    /// </summary>
    internal const string ModelInstructions = Opening + "and requirements. " + Rules;

    /// <summary>
    /// Tells a model of a PC that is connected to a host that a read reaches the host only when it asks for it, and
    /// that a change stays on this PC.
    /// </summary>
    /// <remarks>
    /// While a change is made on this PC only, a read that names no storage reads this PC too, so a model never changes
    /// a thing of this PC with the ID and the version it read on the host. The instructions of all modules share one
    /// budget, so this states only the rule; the argument and the tool descriptions say the rest.
    /// </remarks>
    internal const string ConnectedStorages =
        " With a host, " + DesignerReadTools.CatalogName + " and " + DesignerReadTools.ReadName + " read it only with storage connected; " +
        DesignerRequestTools.ChangeName + " writes on this PC only.";

    private RequestRegistry<DesignerRequestOperations>? _requests;

    private bool Providers => _storage.Ports.HasFlag(DesignerStoragePorts.Providers);

    private bool Shared => _storage.Kind == InstallationKind.Shared;

    private bool KeepsEvidence => Shared && _storage.Ports.HasFlag(DesignerStoragePorts.Evidence);

    // The registry follows the kind of the storage. It is built on first use, as the module is composed, and stops the
    // composition when a request type has no text.
    private RequestRegistry<DesignerRequestOperations> Requests => _requests ??= DesignerRequestCatalog.Create(_storage.Kind, KeepsEvidence);

    /// <inheritdoc />
    /// <remarks>
    /// <para>
    /// What needs the provider connections of a PC is registered only when the installation serves them, so nothing
    /// asks for a provider service that is not there.
    /// </para>
    /// <para>
    /// The pipeline of typed requests is registered here, once, as <see cref="RequestPipeline{TServices}"/> of
    /// <see cref="DesignerRequestOperations"/>, for the kind of the storage and with the request log as its recorder.
    /// <c>designer_change</c> runs on that instance, and a host that composes the module and maps the Designer API
    /// resolves the same instance for its route of typed requests.
    /// </para>
    /// </remarks>
    /// <exception cref="InvalidOperationException">The storage registers no <see cref="IDesignerRequestStore"/>.</exception>
    public void ConfigureServices(IServiceCollection services)
    {
        string instructions = Providers && !Shared ? Instructions : ModelInstructions;
        services.AddServerInstructions(_storage.Kind == InstallationKind.Connected ? instructions + ConnectedStorages : instructions);
        _storage.ConfigureServices(services);
        if (!services.Any(service => service.ServiceType == typeof(IDesignerRequestStore)))
        {
            // Without it designer_change would be listed and fail at its first call, so the composition stops here.
            throw new InvalidOperationException($"The Designer storage registers no {nameof(IDesignerRequestStore)}, so " +
                $"{DesignerRequestTools.ChangeName} cannot run a request. Register it in {nameof(IDesignerStorageProvider)}.ConfigureServices.");
        }

        RequestRegistry<DesignerRequestOperations> requests = Requests;
        services.AddRequestLog();
        services.AddSingleton(provider => new RequestPipeline<DesignerRequestOperations>(requests, DesignerToolPolicy.Invocation,
            provider.GetRequiredService<IRequestRecorder>()));
        services.AddSingleton(new DesignerInstallation(_storage.Kind));
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<IDesignerDefinitions, DesignerDefinitions>();
        services.AddSingleton<IDesignerProcesses, DesignerProcesses>();
        services.AddSingleton<IDesignerScenarioCreation, DesignerScenarioCreation>();
        services.AddSingleton<IDesignerRequirements, DesignerRequirements>();
        services.TryAddSingleton<IRequirementCatalogue, DesignerRequirements>();
        if (KeepsEvidence)
        {
            AddRecordedEvidence(services);
            return;
        }

        if (!Providers)
        {
            return;
        }

        services.TryAddSingleton<InspectionPreviews>();
        services.AddHostActor();
        services.TryAddSingleton<IDesignerDiagnostics, LoggedDesignerDiagnostics>();
        // Workspace owns the provider connections and their adapters. Designer adds the evidence capture on top.
        services.TryAddSingleton<IHostedGitSourceReader, HostedGitSource>();
        services.AddSingleton<HostedSourceAccess>();
        services.AddSingleton<ISourceVisibility>(provider => provider.GetRequiredService<HostedSourceAccess>());
        services.AddSingleton<WorkItemMetadata>();
        services.AddSingleton<IWorkItemDetails>(provider => provider.GetRequiredService<WorkItemMetadata>());
        services.AddSingleton<IDesignerSources, DesignerSources>();
        services.AddSingleton<IDesignerEvidence, DesignerEvidence>();
        services.AddSingleton<IDesignerWorkItems, DesignerWorkItems>();
        services.AddSingleton<IDesignerTraces, DesignerTraces>();
        if (_storage.Kind == InstallationKind.Connected)
        {
            AddEvidenceOfTheHost(services);
        }
    }

    // What a host without provider access needs: the reads show what was recorded, and the request types fill it.
    private static void AddRecordedEvidence(IServiceCollection services)
    {
        Type[] stores =
        [
            typeof(IDesignerStore<IDesignerSourceReader, IDesignerSourceWriter>), typeof(IDesignerStore<IDesignerEvidenceReader, IDesignerEvidenceWriter>),
            typeof(IDesignerStore<IDesignerWorkItemReader, IDesignerWorkItemWriter>), typeof(IDesignerReadStore<IDesignerTraceReader>)
        ];
        if (stores.FirstOrDefault(store => services.All(service => service.ServiceType != store)) is { } missing)
        {
            throw new InvalidOperationException($"The Designer storage offers {nameof(DesignerStoragePorts.Evidence)} and registers no store for " +
                $"{missing.GetGenericArguments()[0].Name}.");
        }

        services.AddSingleton(DesignerTraceLimits.OfHost);
        services.AddSingleton<ISourceVisibility, RecordedSources>();
        services.AddSingleton<IWorkItemDetails, RecordedWorkItems>();
        services.AddSingleton<IDesignerSourceRecords, DesignerSourceRecords>();
        services.AddSingleton<IDesignerEvidenceRecords, DesignerEvidenceRecords>();
        services.AddSingleton<IDesignerWorkItemRecords, DesignerWorkItemRecords>();
        services.AddSingleton<IDesignerTraces, DesignerTraces>();
    }

    // The provider is read here with the access of this PC, and the record goes to the host. The storage registers the
    // records of the host under the same key.
    private static void AddEvidenceOfTheHost(IServiceCollection services)
    {
        services.AddKeyedSingleton<IDesignerSources>(DesignerStorage.Connected, (provider, key) => new ConnectedDesignerSources(
            provider.GetRequiredKeyedService<IDesignerSourceRecords>(key),
            provider.GetRequiredService<IDesignerSources>(),
            provider.GetRequiredService<IWorkspaceProviderConnections>(),
            provider.GetRequiredService<HostedSourceAccess>(),
            provider.GetRequiredService<IHostedGitSourceReader>(),
            provider.GetRequiredService<TimeProvider>()));
        services.AddKeyedSingleton<IDesignerEvidence>(DesignerStorage.Connected, (provider, key) => new ConnectedDesignerEvidence(
            provider.GetRequiredKeyedService<IDesignerEvidenceRecords>(key),
            provider.GetRequiredKeyedService<IDesignerSourceRecords>(key),
            provider.GetRequiredService<IWorkspaceProviderConnections>(),
            provider.GetRequiredService<HostedSourceAccess>(),
            provider.GetRequiredService<IHostedGitSourceReader>(),
            provider.GetRequiredService<TimeProvider>(),
            provider.GetRequiredService<InspectionPreviews>(),
            provider.GetService<HostSourceText>() ?? HostSourceText.Off));
        services.AddKeyedSingleton<IDesignerWorkItems>(DesignerStorage.Connected, (provider, key) => new ConnectedDesignerWorkItems(
            provider.GetRequiredKeyedService<IDesignerWorkItemRecords>(key),
            provider.GetRequiredService<IDesignerWorkItems>(),
            provider.GetRequiredService<IWorkspaceProviderConnections>(),
            provider.GetRequiredService<WorkItemMetadata>()));
    }

    /// <inheritdoc />
    /// <remarks>
    /// <para>
    /// The reads by address and the typed requests are offered on every kind of installation. The registry of the
    /// request types follows the kind of the storage, and the operations a request runs on are resolved from the
    /// services of the installation for each call: those without a key, so a change is made in the database of the
    /// installation on every kind.
    /// </para>
    /// <para>
    /// The reads by address take a storage. Their storages are composed here from the services the installation
    /// registered: the local ones always, and those of a host under the key of the connected storage when there is one.
    /// </para>
    /// <para>
    /// On a PC the tools that list workspaces, contexts and scenarios and read a flow take a storage too, composed in
    /// the same way. They list the argument on a connected PC only.
    /// </para>
    /// <para>The prompts name the evidence tools, so they are offered only with the provider ports.</para>
    /// </remarks>
    public void ConfigureMcp(IMcpServerBuilder server)
    {
        RequestRegistry<DesignerRequestOperations> requests = Requests;
        server.Services.AddSingleton<DesignerChangeContracts>();
        server.Services.AddSingleton(DesignerStorages.Compose);
        server.Services.TryAddTransient(provider => ActivatorUtilities.CreateInstance<DesignerRequestOperations>(provider));
        AddTool<DesignerReadTools>(server, nameof(DesignerReadTools.Catalog), DesignerReadTools.DeclareCatalog);
        AddTool<DesignerReadTools>(server, nameof(DesignerReadTools.Read), DesignerReadTools.Declare);
        AddTool<DesignerRequestTools>(server, nameof(DesignerRequestTools.Change), tool => DesignerRequestTools.Declare(tool, requests));
        if (Shared)
        {
            return;
        }

        InstallationKind kind = _storage.Kind;
        server.Services.AddSingleton(services => DesignerModelStorages.Compose(services, kind));
        DesignerStorageTools.Add<DesignerDefinitionTools>(server, kind);
        DesignerStorageTools.Add<DesignerProcessTools>(server, kind)
            .WithDescribedTools<DesignerScenarioCreationTools>(DesignerSchemaText.Descriptions)
            .WithDescribedTools<DesignerRequirementTools>(DesignerSchemaText.Descriptions);
        if (Providers)
        {
            server.Services.AddSingleton(services => DesignerEvidenceStorages.Compose(services, kind));
            DesignerStorageTools.Add<DesignerSourceTools>(server, kind);
            DesignerStorageTools.Add<DesignerEvidenceTools>(server, kind);
            DesignerStorageTools.Add<DesignerTraceTools>(server, kind);
            DesignerStorageTools.Add<DesignerWorkItemTools>(server, kind);
            server.WithPrompts<DesignerPrompts>();
        }
    }

    // Registers one tool method as WithDescribedTools does, and completes its protocol definition with what the
    // attributes of the method cannot state.
    private static void AddTool<TTools>(IMcpServerBuilder server, string methodName, Action<Tool> declare)
        where TTools : class
    {
        MethodInfo method = typeof(TTools).GetMethod(methodName)
            ?? throw new InvalidOperationException($"Missing Designer tool method '{methodName}'.");
        server.Services.AddSingleton(services =>
        {
            var tool = McpServerTool.Create(method, context => ActivatorUtilities.CreateInstance<TTools>(context.Services!),
                new McpServerToolCreateOptions { Services = services, SchemaCreateOptions = DesignerSchemaText.Descriptions.SchemaOptions });
            declare(tool.ProtocolTool);
            return tool;
        });
    }

    /// <inheritdoc />
    /// <exception cref="InvalidOperationException">
    /// A host that keeps evidence registers a second service that decides what a trace shows. The last registration would
    /// win without a word, so the start stops.
    /// </exception>
    public ValueTask InitializeAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(services);
        if (KeepsEvidence)
        {
            RequireOne<ISourceVisibility>(services);
            RequireOne<IWorkItemDetails>(services);
        }

        return _storage.InitializeAsync(services, cancellationToken);
    }

    private static void RequireOne<T>(IServiceProvider services) where T : notnull
    {
        if (services.GetServices<T>().Count() != 1)
        {
            throw new InvalidOperationException($"The Designer module registers {typeof(T).Name} on a host that keeps evidence, and the host registers " +
                "it again. Remove the registration of the host.");
        }
    }
}
