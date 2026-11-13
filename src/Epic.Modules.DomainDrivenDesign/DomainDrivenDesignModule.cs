using Epic.DomainDrivenDesign.Domain;
using Epic.DomainDrivenDesign.Data.Sql;
using Epic.Infra.Sqlite;
using Epic.Mcp;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Epic.Modules.DomainDrivenDesign;

/// <summary>
/// Owns definition editing and attaches its tools to the native app selected by the host.
/// </summary>
public sealed class DomainDrivenDesignModule : IMcpModule, IMcpAppIntegration
{
    private string? appResourceUri;
    /// <summary>
    /// Keeps selection and runtime identity tied to this module.
    /// </summary>
    public const string ModuleId = "domain-driven-design";

    /// <inheritdoc/>
    public string Id => ModuleId;
    /// <inheritdoc/>
    public string AppHostModuleId => "workspace";
    /// <inheritdoc/>
    public void AttachToApp(string resourceUri) => appResourceUri = resourceUri;
    /// <inheritdoc/>
    public IReadOnlyCollection<McpFeature> Features => [.. DomainDrivenDesignTools.Names.Select(name => new McpFeature("tool", name))];
    /// <inheritdoc/>
    public IReadOnlyCollection<ModuleCapability> Capabilities => [new("domain-driven-design.read", "domain_driven_design_model_get"), new("domain-driven-design.write", "domain_driven_design_context_create")];
    /// <inheritdoc/>
    public void ConfigureServices(IServiceCollection services)
    {
        services.AddDomainDrivenDesignDataSql(EpicDatabase.ResolvePath());
        services.AddSingleton<DefinitionService>();
    }
    /// <inheritdoc/>
    public void ConfigureMcp(IMcpServerBuilder server) => DomainDrivenDesignTools.Register(server,
        appResourceUri ?? throw new InvalidOperationException("DomainDrivenDesign requires a Workspace app host."));
    /// <inheritdoc/>
    public ValueTask InitializeAsync(IServiceProvider services, CancellationToken cancellationToken) =>
        DomainDrivenDesignSqlRegistration.VerifySchemaAsync(EpicDatabase.ResolvePath(), cancellationToken, services.GetService<ILogger<DomainDrivenDesignModule>>());
}
