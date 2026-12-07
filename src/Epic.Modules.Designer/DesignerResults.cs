using System.ComponentModel;
using Epic.Designer.Contracts;

namespace Epic.Modules.Designer;

/// <summary>
/// Declares what the Designer workspace list returns, so its output schema and its result are one contract.
/// </summary>
/// <param name="Workspaces">The workspaces Designer can use.</param>
internal sealed record DesignerWorkspaceList(
    [property: Description("The Epic workspaces available to Designer.")] IReadOnlyList<DesignerWorkspace> Workspaces);

/// <summary>
/// Describes one workspace a Designer caller can select.
/// </summary>
/// <param name="Id">Stable workspace identity.</param>
/// <param name="Code">Short code the app can show while refreshing the workspace catalog.</param>
/// <param name="Name">Display name of the workspace.</param>
internal sealed record DesignerWorkspace(
    [property: Description("Workspace ID. Pass it as workspaceId to the other Designer tools.")] Guid Id,
    [property: Description("Short code of the workspace.")] string Code,
    [property: Description("Display name of the workspace.")] string Name);

/// <summary>
/// Declares what the context definition list returns.
/// </summary>
/// <param name="Domains">The context definitions of the workspace.</param>
internal sealed record DomainList(
    [property: Description("The context definitions of the workspace, without their concepts.")] IReadOnlyList<DomainDetail> Domains);

/// <summary>
/// Declares what the scenario list and the scenario reorder return.
/// </summary>
/// <param name="Scenarios">The scenarios in catalogue order.</param>
internal sealed record ScenarioList(
    [property: Description("The scenarios, each with its narrative, placement, root flow and version.")] IReadOnlyList<ScenarioDetail> Scenarios);

/// <summary>
/// Declares what the process flow list returns.
/// </summary>
/// <param name="Flows">The process flows of the context.</param>
internal sealed record FlowList(
    [property: Description("Every process flow of the context, root flows and child flows alike.")] IReadOnlyList<ProcessFlowDetail> Flows);

/// <summary>
/// Declares what the shared requirement list returns.
/// </summary>
/// <param name="Requirements">The shared requirements of the workspace.</param>
internal sealed record RequirementList(
    [property: Description("The shared requirements of the workspace with their current wording.")] IReadOnlyList<RequirementDetail> Requirements);

/// <summary>
/// Declares what the Git provider endpoint list returns.
/// </summary>
/// <param name="Providers">The provider endpoints of the workspace.</param>
internal sealed record ProviderList(
    [property: Description("The hosted Git provider endpoints registered for the workspace.")] IReadOnlyList<DesignerProvider> Providers);

/// <summary>
/// Declares what the work item provider list returns.
/// </summary>
/// <param name="Connections">The provider connections that can resolve work items.</param>
internal sealed record WorkItemProviderList(
    [property: Description("The workspace's provider connections that can resolve work items.")] IReadOnlyList<WorkItemProviderConnection> Connections);

/// <summary>
/// Confirms that a removal committed.
/// </summary>
/// <param name="Removed">Always true; a removal that did not commit is an error result instead.</param>
internal sealed record DesignerRemoved(
    [property: Description("Always true: the item was removed. A removal that fails returns an error instead.")] bool Removed)
{
    /// <summary>
    /// The one confirmation every removal returns.
    /// </summary>
    internal static DesignerRemoved Instance { get; } = new(true);
}

/// <summary>
/// Confirms that a change committed.
/// </summary>
/// <param name="Saved">Always true; a change that did not commit is an error result instead.</param>
internal sealed record DesignerSaved(
    [property: Description("Always true: the change was saved. A change that fails returns an error instead.")] bool Saved)
{
    /// <summary>
    /// The one confirmation every such change returns.
    /// </summary>
    internal static DesignerSaved Instance { get; } = new(true);
}
