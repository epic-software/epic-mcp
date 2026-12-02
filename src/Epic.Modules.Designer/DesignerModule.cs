using Epic.Designer;
using Epic.Designer.Contracts;
using Epic.Designer.Data.Sql;
using Epic.Infra.Sqlite;
using Epic.Mcp;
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

    /// <inheritdoc />
    public string Id => ModuleId;

    /// <inheritdoc />
    public IReadOnlyCollection<McpFeature> Features =>
    [
        .. DesignerDefinitionTools.Features,
        .. DesignerProcessTools.Features,
        .. DesignerRequirementTools.Features,
        .. DesignerSourceTools.Features,
        .. DesignerEvidenceTools.Features,
        .. DesignerTraceTools.Features,
        .. DesignerWorkItemTools.Features
    ];

    /// <inheritdoc />
    public IReadOnlyCollection<ModuleCapability> Capabilities =>
        [new(DesignerActions.Read, DesignerTraceTools.ScenarioTraceName), new(DesignerActions.Write, DesignerProcessTools.FlowSaveName)];

    /// <inheritdoc />
    public void ConfigureServices(IServiceCollection services) => ConfigureServices(services, EpicDatabase.ResolvePath());

    /// <summary>
    /// Lets the host and isolated fixtures share the same registrations against their own database.
    /// </summary>
    internal static void ConfigureServices(IServiceCollection services, string databasePath)
    {
        services.AddDesignerPersistence(databasePath);
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<InspectionPreviews>();
        services.TryAddSingleton<IAssessmentActor, HostAccountAssessmentActor>();
        services.TryAddSingleton<IDesignerDiagnostics, LoggedDesignerDiagnostics>();
        // Workspace owns the provider connections and their adapters. Designer adds the evidence capture on top.
        services.TryAddSingleton<IHostedGitSourceReader, HostedGitSource>();
        services.AddSingleton<HostedSourceAccess>();
        services.AddSingleton<WorkItemMetadata>();
        services.AddSingleton<IDesignerDefinitions, DesignerDefinitions>();
        services.AddSingleton<IDesignerProcesses, DesignerProcesses>();
        services.AddSingleton<IDesignerRequirements, DesignerRequirements>();
        services.AddSingleton<IDesignerSources, DesignerSources>();
        services.AddSingleton<IDesignerEvidence, DesignerEvidence>();
        services.AddSingleton<IDesignerWorkItems, DesignerWorkItems>();
        services.AddSingleton<IDesignerTraces, DesignerTraces>();
    }

    /// <inheritdoc />
    public void ConfigureMcp(IMcpServerBuilder server) =>
        server
            .WithTools<DesignerDefinitionTools>()
            .WithTools<DesignerProcessTools>()
            .WithTools<DesignerRequirementTools>()
            .WithTools<DesignerSourceTools>()
            .WithTools<DesignerEvidenceTools>()
            .WithTools<DesignerTraceTools>()
            .WithTools<DesignerWorkItemTools>();

    /// <inheritdoc />
    public ValueTask InitializeAsync(IServiceProvider services, CancellationToken cancellationToken) =>
        DesignerPersistence.VerifySchemaAsync(EpicDatabase.ResolvePath(), services.GetService<ILogger<DesignerModule>>(), cancellationToken);
}
