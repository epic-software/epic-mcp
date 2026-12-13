using Epic.Designer;
using Epic.Designer.Contracts;
using Epic.Designer.Data.Sql;
using Epic.Infra.Sqlite;
using Epic.Mcp;
using Epic.Modules.Designer.SchemaText;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace Epic.Modules.Designer;

/// <summary>
/// Owns Designer's feature registration, the wiring of its adapters and its readiness checks.
/// </summary>
public sealed class DesignerModule : IMcpModule
{
    /// <summary>
    /// Identifies Designer in host module selection.
    /// </summary>
    public const string ModuleId = "designer";

    private readonly string _databasePath;

    /// <summary>
    /// Creates the Designer module on the database it is given.
    /// </summary>
    /// <param name="databasePath">
    /// The absolute path of the database. The host that composes the module supplies it: the module reads
    /// nothing from the process and has no default.
    /// </param>
    /// <exception cref="ArgumentException">The database path is null, blank or not absolute.</exception>
    public DesignerModule(string databasePath) => _databasePath = EpicDatabase.RequirePath(databasePath);

    /// <inheritdoc />
    public string Id => ModuleId;

    /// <inheritdoc />
    public IReadOnlyCollection<McpFeature> Features =>
    [
        .. DesignerDefinitionTools.Features,
        .. DesignerProcessTools.Features,
        .. DesignerScenarioCreationTools.Features,
        .. DesignerRequirementTools.Features,
        .. DesignerSourceTools.Features,
        .. DesignerEvidenceTools.Features,
        .. DesignerTraceTools.Features,
        .. DesignerWorkItemTools.Features,
        .. DesignerPrompts.Features
    ];

    /// <inheritdoc />
    public IReadOnlyCollection<ModuleCapability> Capabilities =>
        [new(DesignerActions.Read, DesignerTraceTools.ScenarioTraceName), new(DesignerActions.Write, DesignerProcessTools.FlowSaveName)];

    /// <summary>
    /// Tells a model where Designer IDs come from and the two rules its edits and evidence depend on.
    /// </summary>
    internal const string Instructions =
        "Designer tools model business processes in an Epic workspace: context definitions with concepts, scenarios with process flows and steps, " +
        "shared requirements linked to steps, and implementation evidence read from hosted Git repositories. Start with " + DesignerDefinitionTools.WorkspaceListName +
        " and " + DesignerDefinitionTools.DomainListName + "; resolve existing IDs from reads. A catalogue scenario and a child process flow are different records. " +
        "Every edit carries the version or wording version of the latest read; " +
        "when a save reports that the model changed, read it again instead of guessing the version. To record evidence for a scenario, read " +
        DesignerTraceTools.ScenarioTraceName + ", take the branch head from " + DesignerSourceTools.GitSourceInspectName + ", preview the code with " +
        DesignerEvidenceTools.GitCodeInspectName + " and pass its previewId to " + DesignerEvidenceTools.ImplementationUpdateRecordName + ".";

    /// <inheritdoc />
    public void ConfigureServices(IServiceCollection services) => ConfigureServices(services, _databasePath);

    /// <summary>
    /// Lets the host and isolated fixtures share the same registrations against their own database.
    /// </summary>
    internal static void ConfigureServices(IServiceCollection services, string databasePath)
    {
        services.AddServerInstructions(Instructions);
        services.AddDesignerPersistence(databasePath);
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<InspectionPreviews>();
        services.AddHostActor();
        services.TryAddSingleton<IDesignerDiagnostics, LoggedDesignerDiagnostics>();
        // Workspace owns the provider connections and their adapters. Designer adds the evidence capture on top.
        services.TryAddSingleton<IHostedGitSourceReader, HostedGitSource>();
        services.AddSingleton<HostedSourceAccess>();
        services.AddSingleton<WorkItemMetadata>();
        services.AddSingleton<IDesignerDefinitions, DesignerDefinitions>();
        services.AddSingleton<IDesignerProcesses, DesignerProcesses>();
        services.AddSingleton<IDesignerScenarioCreation, DesignerScenarioCreation>();
        services.AddSingleton<IDesignerRequirements, DesignerRequirements>();
        services.AddSingleton<IDesignerSources, DesignerSources>();
        services.AddSingleton<IDesignerEvidence, DesignerEvidence>();
        services.AddSingleton<IDesignerWorkItems, DesignerWorkItems>();
        services.AddSingleton<IDesignerTraces, DesignerTraces>();
    }

    /// <inheritdoc />
    public void ConfigureMcp(IMcpServerBuilder server) =>
        server
            .WithDescribedTools<DesignerDefinitionTools>(DesignerSchemaText.Descriptions)
            .WithDescribedTools<DesignerProcessTools>(DesignerSchemaText.Descriptions)
            .WithDescribedTools<DesignerScenarioCreationTools>(DesignerSchemaText.Descriptions)
            .WithDescribedTools<DesignerRequirementTools>(DesignerSchemaText.Descriptions)
            .WithDescribedTools<DesignerSourceTools>(DesignerSchemaText.Descriptions)
            .WithDescribedTools<DesignerEvidenceTools>(DesignerSchemaText.Descriptions)
            .WithDescribedTools<DesignerTraceTools>(DesignerSchemaText.Descriptions)
            .WithDescribedTools<DesignerWorkItemTools>(DesignerSchemaText.Descriptions)
            .WithPrompts<DesignerPrompts>();

    /// <inheritdoc />
    public ValueTask InitializeAsync(IServiceProvider services, CancellationToken cancellationToken) =>
        DesignerPersistence.VerifySchemaAsync(_databasePath, services.GetService<ILogger<DesignerModule>>(), cancellationToken);
}
