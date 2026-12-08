using System.ComponentModel;
using System.Text.Json;
using Epic.Mcp;
using Epic.Reviews;
using Epic.Reviews.Contracts;
using Epic.Reviews.Contracts.Findings;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Epic.Modules.Reviews;

/// <summary>
/// Exposes Finding registration and retrieval as MCP tools and one resource.
/// </summary>
/// <remarks>
/// An instance serves one call. Every operation demands its capability first. The class and its tool methods are
/// <c>partial</c> so the MCP SDK generator copies each <c>param</c> text into the input schema. The Finding text
/// these tools return is what an agent registered itself, so the results carry no third-party notice.
/// </remarks>
/// <param name="findings">The Finding use cases.</param>
/// <param name="authorization">Caller permission and operation-budget policy.</param>
[McpServerToolType, McpServerResourceType]
public sealed partial class FindingTools(IFindingService findings, ICapabilityAuthorization authorization)
{
    /// <summary>
    /// The name of the tool that registers a Finding.
    /// </summary>
    public const string RegisterName = "reviews_finding_register";

    /// <summary>
    /// The name of the tool that reads one Finding.
    /// </summary>
    public const string GetName = "reviews_finding_get";

    /// <summary>
    /// The name of the tool that lists recent Findings.
    /// </summary>
    public const string QueryName = "reviews_findings_query";

    /// <summary>
    /// The name of the resource that lists recent Findings.
    /// </summary>
    public const string RecentName = "findings_recent";

    /// <summary>
    /// Registers a Finding once per operation key.
    /// </summary>
    /// <param name="request">The Finding to register: its text, the repository and revision it concerns, and its evidence.</param>
    /// <param name="cancellationToken">Cancels admission and persistence; it cannot undo a committed write.</param>
    /// <returns>
    /// The committed Finding, or the original one when the same request is repeated; an error result that states
    /// the write outcome when the request is refused, conflicts or storage fails.
    /// </returns>
    [McpServerTool(Name = RegisterName, Title = "Register a Finding", ReadOnly = false, Destructive = false, Idempotent = true,
        OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(FindingResponse))]
    [Description("Persist a Finding with a stable operation key. Reuse that key after response loss.")]
    public partial Task<CallToolResult> RegisterAsync(RegisterFindingRequest request, CancellationToken cancellationToken) =>
        ReviewsToolPolicy.RunAsync(authorization, [ReviewsActions.Register], () => findings.RegisterAsync(request, cancellationToken).AsTask());

    /// <summary>
    /// Reads one Finding with both pinned revisions.
    /// </summary>
    /// <param name="id">The Finding's ID or its display ID such as FND-0001, from reviews_finding_register or reviews_findings_query.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The persisted Finding, or an error result that names the ID when no Finding has it.</returns>
    [McpServerTool(Name = GetName, Title = "Read a registered Finding", ReadOnly = true, Destructive = false, Idempotent = true,
        OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(FindingResponse))]
    [Description("Read a persisted Finding by retained identity or short display ID.")]
    public partial Task<CallToolResult> GetAsync(string id, CancellationToken cancellationToken) =>
        ReviewsToolPolicy.RunAsync(authorization, [ReviewsActions.Read], async () =>
            await findings.GetAsync(id, cancellationToken) is { } finding
                ? ToolResults.Ok(finding)
                : ToolResults.Error(ModuleFailure.NotFound, $"Finding '{id}' does not exist."));

    /// <summary>
    /// Lists the most recent Findings, optionally filtered by title or description.
    /// </summary>
    /// <param name="text">Text to look for in the title or description, ignoring case; null or omitted lists the most recent Findings.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>At most 100 matches ordered by creation time descending, then retained identity.</returns>
    [McpServerTool(Name = QueryName, Title = "Search registered Findings", ReadOnly = true, Destructive = false, Idempotent = true,
        OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(FindingQueryResult))]
    [Description("Query at most 100 recent Findings by title or description.")]
    public partial Task<CallToolResult> QueryAsync(string? text = null, CancellationToken cancellationToken = default) =>
        ReviewsToolPolicy.RunAsync(authorization, [ReviewsActions.Query], async () =>
            new FindingQueryResult(await findings.QueryAsync(text, cancellationToken)));

    /// <summary>
    /// Serializes the most recent Findings as a resource.
    /// </summary>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>Camel-case JSON for up to 100 recent Findings.</returns>
    /// <exception cref="ModelContextProtocol.McpException">The caller lacks the capability or storage failed.</exception>
    [McpServerResource(Name = RecentName, Title = "Recent Findings", UriTemplate = "findings://recent", MimeType = "application/json")]
    [Description("The 100 most recently registered Findings as a JSON list, newest first, without evidence detail. The same list reviews_findings_query returns without search text.")]
    public async ValueTask<string> RecentAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<FindingResponse> recent = await ReviewsToolPolicy.ExecuteAsync(authorization, ReviewsActions.Query, () => findings.QueryAsync(null, cancellationToken));
        return JsonSerializer.Serialize(recent, ModuleContract.Json);
    }
}

/// <summary>
/// Dispatches the Reviews HTTP actions to the Finding use cases.
/// </summary>
/// <remarks>The host answers malformed JSON input with its own invalid-input response; this class reports business failures.</remarks>
/// <param name="findings">The Finding use cases.</param>
/// <param name="authorization">Caller permission and operation-budget policy.</param>
internal sealed class FindingActions(IFindingService findings, ICapabilityAuthorization authorization) : IModuleActions
{
    private const string IdProperty = "id";
    private const string TextProperty = "text";

    /// <inheritdoc/>
    public string ModuleId => ReviewsModule.ModuleId;

    /// <inheritdoc/>
    public async ValueTask<object?> InvokeAsync(string action, JsonElement input, CancellationToken cancellationToken)
    {
        authorization.Demand(action);
        return await ReviewsToolPolicy.ExecuteAsync<object?>(async () => action switch
        {
            ReviewsActions.Register => await findings.RegisterAsync(Registration(input), cancellationToken),
            ReviewsActions.Read => await findings.GetAsync(
                Text(input, IdProperty) ?? throw new ReviewValidationException($"Action input requires the text property '{IdProperty}'."), cancellationToken),
            ReviewsActions.Query => await findings.QueryAsync(Text(input, TextProperty), cancellationToken),
            _ => throw new ArgumentException("Unknown action.", nameof(action))
        });
    }

    private static RegisterFindingRequest Registration(JsonElement input)
    {
        try
        {
            return input.Deserialize<RegisterFindingRequest>(ModuleContract.Json)
                ?? throw new ReviewValidationException("Action input requires a Finding registration.");
        }
        catch (JsonException error)
        {
            throw new ReviewValidationException("Action input is not a valid Finding registration.", error);
        }
    }

    // Reads an optional text property. An absent property and a JSON null both mean "not given".
    private static string? Text(JsonElement input, string property)
    {
        if (input.ValueKind != JsonValueKind.Object)
        {
            throw new ReviewValidationException("Action input must be a JSON object.");
        }

        if (!input.TryGetProperty(property, out JsonElement value) || value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        return value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : throw new ReviewValidationException($"Action input property '{property}' must be text.");
    }
}
