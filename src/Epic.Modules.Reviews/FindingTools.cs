using System.ComponentModel;
using System.Text.Json;
using Epic.Mcp;
using Epic.Reviews;
using ModelContextProtocol.Server;

namespace Epic.Modules.Reviews;

/// <summary>
/// Provides stateless explicitly registered MCP façades for the owning module.
/// </summary>
[McpServerToolType, McpServerResourceType]
public sealed class FindingTools
{
    /// <summary>
    /// Authorizes durable registration with caller-owned replay identity.
    /// </summary>
    /// <param name="request">Non-null caller-owned request matching this primitive's input schema.</param>
    /// <param name="service">Module-owned application service supplied by DI.</param>
    /// <param name="authorization">Caller permission and operation-budget policy.</param>
    /// <param name="cancellationToken">Caller cancellation forwarded to awaited application work; it cannot undo a committed write.</param>
    /// <returns>The committed or reconciled Finding.</returns>
    /// <exception cref="ModelContextProtocol.McpException">The caller is not permitted to use this capability, the request is invalid or storage failed.</exception>
    [McpServerTool(Name = "findings_register"), Description("Persist a Finding with a stable operation key. Reuse that key after response loss.")]
    public static ValueTask<Finding> RegisterAsync(RegisterFinding request, FindingService service,
        ICapabilityAuthorization authorization, CancellationToken cancellationToken)
    {
        return FindingProtocol.Execute(authorization, ReviewsActions.Register, () => service.RegisterAsync(request, cancellationToken));
    }
    /// <summary>
    /// Authorizes retrieval of one durable Finding.
    /// </summary>
    /// <param name="id">Retained Finding identity or short display ID.</param>
    /// <param name="service">Module-owned application service supplied by DI.</param>
    /// <param name="authorization">Caller permission and operation-budget policy.</param>
    /// <param name="cancellationToken">Caller cancellation forwarded to awaited application work; it cannot undo a committed write.</param>
    /// <returns>The persisted Finding, or null when absent.</returns>
    /// <exception cref="ModelContextProtocol.McpException">The caller is not permitted to use this capability, the request is invalid or storage failed.</exception>
    [McpServerTool(Name = "findings_get"), Description("Read a persisted Finding by retained identity or short display ID.")]
    public static ValueTask<Finding?> GetAsync(string id, FindingService service, ICapabilityAuthorization authorization, CancellationToken cancellationToken)
    {
        return FindingProtocol.Execute(authorization, ReviewsActions.Read, () => service.GetAsync(id, cancellationToken));
    }
    /// <summary>
    /// Authorizes the bounded recent Finding query.
    /// </summary>
    /// <param name="service">Module-owned application service supplied by DI.</param>
    /// <param name="authorization">Caller permission and operation-budget policy.</param>
    /// <param name="cancellationToken">Caller cancellation forwarded to awaited application work; it cannot undo a committed write.</param>
    /// <param name="text">Optional trimmed search text; null means all recent Findings.</param>
    /// <returns>At most 100 matches ordered by creation time descending, then retained identity.</returns>
    /// <exception cref="ModelContextProtocol.McpException">The caller is not permitted to use this capability, the request is invalid or storage failed.</exception>
    [McpServerTool(Name = "findings_query"), Description("Query at most 100 recent Findings by title or description.")]
    public static ValueTask<IReadOnlyList<Finding>> QueryAsync(FindingService service, ICapabilityAuthorization authorization,
        CancellationToken cancellationToken, string? text = null)
    {
        return FindingProtocol.Execute(authorization, ReviewsActions.Query, () => service.QueryAsync(text, cancellationToken));
    }
    /// <summary>
    /// Authorizes and serializes a recent Finding view.
    /// </summary>
    /// <param name="service">Module-owned application service supplied by DI.</param>
    /// <param name="authorization">Caller permission and operation-budget policy.</param>
    /// <param name="cancellationToken">Caller cancellation forwarded to awaited application work; it cannot undo a committed write.</param>
    /// <returns>Camel-case JSON for up to 100 recent Findings.</returns>
    /// <exception cref="ModelContextProtocol.McpException">The caller is not permitted to use this capability, the request is invalid or storage failed.</exception>
    [McpServerResource(Name = "findings_recent", UriTemplate = "findings://recent", MimeType = "application/json")]
    public static async ValueTask<string> RecentAsync(FindingService service, ICapabilityAuthorization authorization, CancellationToken cancellationToken)
    {
        return JsonSerializer.Serialize(await FindingProtocol.Execute(authorization, ReviewsActions.Query, () => service.QueryAsync(null, cancellationToken)), ModuleContract.Json);
    }
}

/// <summary>
/// Keeps module-owned JSON dispatch and authorization outside the host composition root.
/// </summary>
/// <param name="service">Module-owned application service.</param>
/// <param name="authorization">Caller permission and operation-budget policy.</param>
internal sealed class FindingActions(FindingService service, ICapabilityAuthorization authorization) : IModuleActions
{
    /// <inheritdoc/>
    public string ModuleId => ReviewsModule.ModuleId;
    /// <inheritdoc/>
    public async ValueTask<object?> InvokeAsync(string action, JsonElement input, CancellationToken cancellationToken)
    {
        authorization.Demand(action);
        return await FindingProtocol.Execute<object?>(async () => action switch
        {
            ReviewsActions.Register => await service.RegisterAsync(input.Deserialize<RegisterFinding>(ModuleContract.Json)!, cancellationToken),
            ReviewsActions.Read => await service.GetAsync(input.GetProperty("id").GetString()!, cancellationToken),
            ReviewsActions.Query => await service.QueryAsync(input.TryGetProperty("text", out JsonElement text) ? text.GetString() : null, cancellationToken),
            _ => throw new ArgumentException("Unknown action.")
        });
    }
}
