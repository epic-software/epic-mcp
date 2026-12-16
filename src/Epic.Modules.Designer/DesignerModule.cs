using System.Reflection;
using Epic.Designer;
using Epic.Designer.Contracts;
using Epic.Designer.Requests;
using Epic.Mcp;
using Epic.Modules.Designer.Reading;
using Epic.Modules.Designer.Requests;
using Epic.Modules.Designer.SchemaText;
using Epic.Requests;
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
    /// The tools that read by address and take typed requests are features on every kind of installation. A tool that
    /// needs a port the installation does not serve is not a feature of the module.
    /// </remarks>
    public IReadOnlyCollection<McpFeature> Features => Providers
        ?
        [
            .. DesignerReadTools.Features,
            new("tool", DesignerRequestTools.ChangeName),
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
            .. DesignerReadTools.Features,
            new("tool", DesignerRequestTools.ChangeName),
            .. DesignerDefinitionTools.Features,
            .. DesignerProcessTools.Features,
            .. DesignerScenarioCreationTools.Features,
            .. DesignerRequirementTools.Features
        ];

    /// <inheritdoc />
    /// <remarks>Reading starts at the catalogue of a workspace and writing goes through typed requests, on every kind of installation.</remarks>
    public IReadOnlyCollection<ModuleCapability> Capabilities =>
    [
        new(DesignerActions.Read, DesignerReadTools.CatalogName),
        new(DesignerActions.Write, DesignerRequestTools.ChangeName)
    ];

    private const string Opening =
        "Designer models business processes in a workspace: contexts with concepts, scenarios with flows and steps, ";

    // The instructions of all modules share one budget, so each rule is one short sentence.
    private const string Rules =
        "Start with " + DesignerReadTools.CatalogName + ", read its addresses with " + DesignerReadTools.ReadName +
        " and change the model with " + DesignerRequestTools.ChangeName + " after reading the contract of the request type. " +
        "A catalogue scenario is not a child process flow. An edit carries the version of the latest read: after a conflict, " +
        "read it again.";

    /// <summary>
    /// Tells a model where Designer IDs come from and the two rules its edits and evidence depend on.
    /// </summary>
    internal const string Instructions =
        Opening + "shared requirements and Git evidence. " + Rules + " To record evidence, read " +
        DesignerTraceTools.ScenarioTraceName + ", take the branch head from " + DesignerSourceTools.GitSourceInspectName +
        " and pass the previewId of " + DesignerEvidenceTools.GitCodeInspectName + " to " +
        DesignerEvidenceTools.ImplementationUpdateRecordName + ".";

    /// <summary>
    /// Tells a model of an installation without the provider ports where Designer IDs come from and the rule its edits
    /// depend on. It names no tool that the installation does not offer.
    /// </summary>
    internal const string ModelInstructions = Opening + "and shared requirements. " + Rules;

    /// <summary>
    /// Tells a model of a PC that is connected to a host how a read picks between the models of the host and those of
    /// this PC, and that a change stays on this PC, in the words the instructions of Index use for the same facts.
    /// </summary>
    /// <remarks>
    /// The instructions of all modules share one budget, so this states only the two rules; the argument and the
    /// tool descriptions say the rest.
    /// </remarks>
    internal const string ConnectedStorages =
        " With a host, " + DesignerReadTools.CatalogName + " and " + DesignerReadTools.ReadName +
        " read its models unless they pass storage local; " + DesignerRequestTools.ChangeName + " writes on this PC only.";

    private RequestRegistry<DesignerRequestOperations>? _requests;

    private bool Providers => _storage.Ports.HasFlag(DesignerStoragePorts.Providers);

    // The registry follows the kind of the storage. It is built on first use, as the module is composed, and stops the
    // composition when a request type has no text.
    private RequestRegistry<DesignerRequestOperations> Requests => _requests ??= DesignerRequestCatalog.Create(_storage.Kind);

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
    public void ConfigureServices(IServiceCollection services)
    {
        string instructions = Providers ? Instructions : ModelInstructions;
        services.AddServerInstructions(_storage.Kind == InstallationKind.Connected ? instructions + ConnectedStorages : instructions);
        _storage.ConfigureServices(services);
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
        services.AddSingleton<WorkItemMetadata>();
        services.AddSingleton<IDesignerSources, DesignerSources>();
        services.AddSingleton<IDesignerEvidence, DesignerEvidence>();
        services.AddSingleton<IDesignerWorkItems, DesignerWorkItems>();
        services.AddSingleton<IDesignerTraces, DesignerTraces>();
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
        server
            .WithDescribedTools<DesignerDefinitionTools>(DesignerSchemaText.Descriptions)
            .WithDescribedTools<DesignerProcessTools>(DesignerSchemaText.Descriptions)
            .WithDescribedTools<DesignerScenarioCreationTools>(DesignerSchemaText.Descriptions)
            .WithDescribedTools<DesignerRequirementTools>(DesignerSchemaText.Descriptions);
        if (Providers)
        {
            server
                .WithDescribedTools<DesignerSourceTools>(DesignerSchemaText.Descriptions)
                .WithDescribedTools<DesignerEvidenceTools>(DesignerSchemaText.Descriptions)
                .WithDescribedTools<DesignerTraceTools>(DesignerSchemaText.Descriptions)
                .WithDescribedTools<DesignerWorkItemTools>(DesignerSchemaText.Descriptions)
                .WithPrompts<DesignerPrompts>();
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
    public ValueTask InitializeAsync(IServiceProvider services, CancellationToken cancellationToken) =>
        _storage.InitializeAsync(services, cancellationToken);
}
