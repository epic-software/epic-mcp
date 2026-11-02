using System.ComponentModel;
using System.Text.Json;
using Epic.Mcp;
using ModelContextProtocol.Server;

namespace Epic.PromptAssistance;

/// <summary>
/// Provides stateless explicitly registered MCP façades for the owning module.
/// </summary>
[McpServerToolType, McpServerResourceType, McpServerPromptType]
public sealed class PromptTools
{
    /// <summary>
    /// Authorizes one-line instruction selection.
    /// </summary>
    /// <param name="prompt">Caller prompt, nonblank and at most 100,000 UTF-16 units.</param>
    /// <param name="service">Module-owned application service supplied by DI.</param>
    /// <param name="authorization">Caller permission and operation-budget policy.</param>
    /// <returns>The selected instruction without a newline.</returns>
    /// <exception cref="UnauthorizedAccessException">The caller is not permitted to use this capability.</exception>
    [McpServerTool(Name = "prompt_select_instruction"), Description("Select one baseline instruction for a prompt.")]
    public static string Select(string prompt, PromptService service, ICapabilityAuthorization authorization)
    {
        authorization.Demand("prompt.select-instruction");
        return service.SelectInstruction(prompt);
    }
    /// <summary>
    /// Authorizes evaluation through the shared optional port.
    /// </summary>
    /// <param name="request">Non-null caller-owned request matching this primitive's input schema.</param>
    /// <param name="evaluator">Selected prompt-evaluation port supplied by DI.</param>
    /// <param name="authorization">Caller permission and operation-budget policy.</param>
    /// <param name="cancellationToken">Caller cancellation forwarded to awaited application work; it cannot undo a committed write.</param>
    /// <returns>The selected evaluator's original result.</returns>
    /// <exception cref="UnauthorizedAccessException">The caller is not permitted to use this capability.</exception>
    [McpServerTool(Name = "prompt_evaluate"), Description("Evaluate prompt specificity with deterministic baseline rules.")]
    public static ValueTask<PromptEvaluationResult> EvaluateAsync(PromptEvaluationRequest request, IPromptEvaluator evaluator,
        ICapabilityAuthorization authorization, CancellationToken cancellationToken)
    {
        authorization.Demand("prompt.evaluate");
        return evaluator.EvaluateAsync(request, cancellationToken);
    }
    /// <summary>
    /// Authorizes a lock-consistent efficiency snapshot.
    /// </summary>
    /// <param name="service">Module-owned application service supplied by DI.</param>
    /// <param name="authorization">Caller permission and operation-budget policy.</param>
    /// <returns>Process-local successful evaluation measurements.</returns>
    /// <exception cref="UnauthorizedAccessException">The caller is not permitted to use this capability.</exception>
    [McpServerTool(Name = "prompt_efficiency_metrics"), Description("Read process-local evaluation counts, characters and average score.")]
    public static EfficiencyMetrics Metrics(PromptService service, ICapabilityAuthorization authorization)
    {
        authorization.Demand("prompt.metrics.read");
        return service.Metrics();
    }
    /// <summary>
    /// Authorizes and serializes efficiency measurements.
    /// </summary>
    /// <param name="service">Module-owned application service supplied by DI.</param>
    /// <param name="authorization">Caller permission and operation-budget policy.</param>
    /// <returns>Camel-case JSON for the efficiency resource.</returns>
    /// <exception cref="UnauthorizedAccessException">The caller is not permitted to use this capability.</exception>
    [McpServerResource(Name = "prompt_metrics", UriTemplate = "prompt://metrics", MimeType = "application/json")]
    public static string MetricsResource(PromptService service, ICapabilityAuthorization authorization) =>
        JsonSerializer.Serialize(Metrics(service, authorization), ModuleContract.Json);

    /// <summary>
    /// Authorizes a prompt contribution without evaluating or recording metrics.
    /// </summary>
    /// <param name="prompt">Caller prompt, nonblank and at most 100,000 UTF-16 units.</param>
    /// <param name="service">Module-owned application service supplied by DI.</param>
    /// <param name="authorization">Caller permission and operation-budget policy.</param>
    /// <returns>The selected instruction, a platform newline and the original prompt.</returns>
    /// <exception cref="UnauthorizedAccessException">The caller is not permitted to use this capability.</exception>
    [McpServerPrompt(Name = "prompt_improve"), Description("Add a focused improvement instruction to a prompt.")]
    public static string Improve(string prompt, PromptService service, ICapabilityAuthorization authorization)
    {
        authorization.Demand("prompt.improve");
        return service.SelectInstruction(prompt) + Environment.NewLine + prompt;
    }
}

/// <summary>
/// Keeps module-owned JSON dispatch and authorization outside the host composition root.
/// </summary>
/// <param name="service">Module-owned application service.</param>
/// <param name="authorization">Caller permission and operation-budget policy.</param>
internal sealed class PromptActions(PromptService service, ICapabilityAuthorization authorization) : IModuleActions
{
    /// <inheritdoc/>
    public string ModuleId => "prompt-assistance";
    /// <inheritdoc/>
    public async ValueTask<object?> InvokeAsync(string action, JsonElement input, CancellationToken cancellationToken)
    {
        authorization.Demand(action);
        return action switch
        {
            "prompt.select-instruction" => service.SelectInstruction(input.GetProperty("prompt").GetString()!),
            "prompt.evaluate" => await service.EvaluateAsync(input.Deserialize<PromptEvaluationRequest>(ModuleContract.Json)!, cancellationToken),
            "prompt.metrics.read" => service.Metrics(),
            "prompt.improve" => service.SelectInstruction(input.GetProperty("prompt").GetString()!) + Environment.NewLine + input.GetProperty("prompt").GetString(),
            _ => throw new ArgumentException("Unknown action.")
        };
    }
}
