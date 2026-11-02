using System.ComponentModel;
using System.Text.Json;
using Epic.Mcp;
using ModelContextProtocol.Server;

namespace Epic.Analysis;

/// <summary>
/// Provides stateless explicitly registered MCP façades for the owning module.
/// </summary>
[McpServerToolType, McpServerResourceType]
public sealed class AnalysisTools
{
    /// <summary>
    /// Authorizes syntax analysis without persisting Findings.
    /// </summary>
    /// <param name="request">Non-null caller-owned request matching this primitive's input schema.</param>
    /// <param name="service">Module-owned application service supplied by DI.</param>
    /// <param name="authorization">Caller permission and operation-budget policy.</param>
    /// <param name="cancellationToken">Caller cancellation forwarded to awaited application work; it cannot undo a committed write.</param>
    /// <returns>The completed process-local analysis result.</returns>
    /// <exception cref="UnauthorizedAccessException">The caller is not permitted to use this capability.</exception>
    [McpServerTool(Name = "analysis_analyze_code"), Description("Return C# syntax issues without persisting Findings.")]
    public static ValueTask<AnalysisResult> AnalyzeAsync(AnalysisRequest request, AnalysisService service,
        ICapabilityAuthorization authorization, CancellationToken cancellationToken)
    {
        authorization.Demand("analysis.analyze");
        return service.AnalyzeAsync(request, cancellationToken);
    }

    /// <summary>
    /// Authorizes retrieval without rerunning the external analyzer.
    /// </summary>
    /// <param name="id">Exact result or Finding identity.</param>
    /// <param name="service">Module-owned application service supplied by DI.</param>
    /// <param name="authorization">Caller permission and operation-budget policy.</param>
    /// <returns>The retained result, or null when absent.</returns>
    /// <exception cref="UnauthorizedAccessException">The caller is not permitted to use this capability.</exception>
    [McpServerTool(Name = "analysis_get_result"), Description("Read a retained analysis result.")]
    public static AnalysisResult? Get(string id, AnalysisService service, ICapabilityAuthorization authorization)
    {
        authorization.Demand("analysis.result.read");
        return service.Get(id);
    }

    /// <summary>
    /// Authorizes a retained-result snapshot for the analysis resource.
    /// </summary>
    /// <param name="service">Module-owned application service supplied by DI.</param>
    /// <param name="authorization">Caller permission and operation-budget policy.</param>
    /// <returns>Camel-case JSON for retained results.</returns>
    /// <exception cref="UnauthorizedAccessException">The caller is not permitted to use this capability.</exception>
    [McpServerResource(Name = "analysis_recent_results", UriTemplate = "analysis://results/recent", MimeType = "application/json")]
    public static string Recent(AnalysisService service, ICapabilityAuthorization authorization)
    {
        authorization.Demand("analysis.result.read");
        return JsonSerializer.Serialize(service.Recent(), ModuleContract.Json);
    }
}

/// <summary>
/// Keeps module-owned JSON dispatch and authorization outside the host composition root.
/// </summary>
/// <param name="service">Module-owned application service.</param>
/// <param name="authorization">Caller permission and operation-budget policy.</param>
internal sealed class AnalysisActions(AnalysisService service, ICapabilityAuthorization authorization) : IModuleActions
{
    /// <inheritdoc/>
    public string ModuleId => "analysis";
    /// <inheritdoc/>
    public async ValueTask<object?> InvokeAsync(string action, JsonElement input, CancellationToken cancellationToken)
    {
        authorization.Demand(action);
        return action switch
        {
            "analysis.analyze" => await service.AnalyzeAsync(input.Deserialize<AnalysisRequest>(ModuleContract.Json)!, cancellationToken),
            "analysis.result.read" => service.Get(input.GetProperty("id").GetString()!),
            _ => throw new ArgumentException("Unknown action.")
        };
    }
}
