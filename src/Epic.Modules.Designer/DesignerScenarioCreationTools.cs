using System.ComponentModel;
using Epic.Designer.Contracts;
using Epic.Mcp;
using Epic.Workspace.Contracts;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Epic.Modules.Designer;

/// <summary>
/// Exposes complete scenario creation and its read-only preview through the Designer capability boundary.
/// </summary>
[McpServerToolType]
internal sealed partial class DesignerScenarioCreationTools(IDesignerScenarioCreation service, ICapabilityAuthorization authorization)
{
    /// <summary>
    /// Names the read-only preview used by the authoring prompt.
    /// </summary>
    internal const string PreviewName = "designer_scenario_preview";

    /// <summary>
    /// Names the complete creation used by the authoring prompt.
    /// </summary>
    internal const string CreateName = "designer_scenario_create";

    /// <summary>
    /// Declares the tools this adapter registers.
    /// </summary>
    internal static IReadOnlyList<McpFeature> Features { get; } = [new("tool", PreviewName), new("tool", CreateName)];

    /// <summary>
    /// Shows the exact scope, structure and links proposed for one new scenario.
    /// </summary>
    /// <param name="plan">One new scenario and its optional flow, steps and requirement bindings.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The proposed scenario, or an actionable error result.</returns>
    [McpServerTool(Name = PreviewName, Title = "Preview a new scenario", ReadOnly = true, Destructive = false, Idempotent = true,
        OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(ScenarioCreationPreview))]
    [Description("Validates one new catalogue scenario and shows its placement, proposed flows, steps and requirement bindings. Use this read-only operation when the person asks to review an outline before saving. For each reviewed binding, copy the preview's requirement descriptionVersion to expectedDescriptionVersion in the creation plan.")]
    public partial Task<CallToolResult> PreviewScenario(ScenarioCreationPlan plan, CancellationToken cancellationToken) =>
        DesignerToolPolicy.RunAsync(authorization, [WorkspaceActions.Read, DesignerActions.Read], () =>
            service.PreviewAsync(RequirePlan(plan), cancellationToken));

    /// <summary>
    /// Creates a scenario and its supplied process and requirement links in one commit.
    /// </summary>
    /// <param name="plan">One new catalogue scenario, with optional new flow and steps and links to existing requirements.</param>
    /// <param name="idempotencyKey">A new UUID for this save intent in its workspace and context. Reuse it with the identical plan after an uncertain result.</param>
    /// <param name="cancellationToken">Cancels the save before it commits.</param>
    /// <returns>The committed scenario and its new identities and links, or an actionable error result.</returns>
    [McpServerTool(Name = CreateName, Title = "Create a scenario", ReadOnly = false, Destructive = false, Idempotent = true,
        OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(ScenarioCreationReceipt))]
    [Description("Creates exactly one new catalogue scenario after the person asks to save. Saves its supplied root flow, subprocesses, steps and links to existing requirements together. An existing scenario ID is a conflict. For a correction, read the existing scenario and use its versioned edit tools.")]
    public partial Task<CallToolResult> CreateScenario(ScenarioCreationPlan plan, Guid idempotencyKey, CancellationToken cancellationToken) =>
        DesignerToolPolicy.RunAsync(authorization, [WorkspaceActions.Write, DesignerActions.Write], () =>
            service.CreateAsync(RequirePlan(plan), idempotencyKey, cancellationToken));

    private static ScenarioCreationPlan RequirePlan(ScenarioCreationPlan? plan) =>
        plan ?? throw new DesignerValidationException("A scenario creation plan is required.");
}
