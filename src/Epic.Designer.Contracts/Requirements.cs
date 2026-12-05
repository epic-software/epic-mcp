using System.ComponentModel;

namespace Epic.Designer.Contracts;

/// <summary>
/// Reuses a workspace requirement or creates its wording atomically with the first link.
/// </summary>
/// <remarks>
/// The member descriptions are what a model reads in the input and output schemas of the tools that carry this record.
/// </remarks>
public sealed record LinkStepRequirement(
    [property: Description("ID of the workspace, from designer_workspace_list.")] Guid WorkspaceId,
    [property: Description("ID of an active step, from designer_flow_read or designer_scenario_trace.")] Guid StepId,
    [property: Description("Requirement ID, such as REQ-01, at most 200 characters; letter case is ignored. An ID from designer_requirement_list reuses that requirement.")]
    string RequirementId,
    [property: Description("Wording of a new requirement. Required when the ID is new; for an existing ID omit it or repeat its exact wording.")]
    string? Description = null);

/// <summary>
/// Changes the shared wording only when the caller has the current wording version.
/// </summary>
public sealed record EditRequirement(
    [property: Description("ID of the workspace, from designer_workspace_list.")] Guid WorkspaceId,
    [property: Description("Requirement ID, from designer_requirement_list.")] string RequirementId,
    [property: Description("The new wording. Every step that uses the requirement shares it.")] string Description,
    [property: Description("Wording version as last read, the descriptionVersion from designer_requirement_list.")] string ExpectedVersion);

/// <summary>
/// Supplies the current requirement wording and its edit precondition.
/// </summary>
public sealed record RequirementDetail(
    [property: Description("Requirement ID, in upper case.")] string Id,
    [property: Description("Current wording of the requirement.")] string Description,
    [property: Description("Hash of the current wording. Pass it as expectedVersion or expectedRequirementVersion.")] string DescriptionVersion);

/// <summary>
/// Confirms the effective association and current requirement wording after linking a step.
/// </summary>
public sealed record StepRequirementLinkReceipt(
    [property: Description("ID of the linked step.")] Guid StepId,
    [property: Description("The requirement with its current wording.")] RequirementDetail Requirement);

/// <summary>
/// Exposes a retained association and the latest authorized assessment for each Git source and ref.
/// </summary>
public sealed record StepRequirementDetail(
    [property: Description("ID of the step.")] Guid StepId,
    [property: Description("The requirement with its current wording.")] RequirementDetail Requirement,
    [property: Description("When the requirement was unlinked from the step, in UTC; null while it is linked.")] DateTimeOffset? UnlinkedAtUtc,
    [property: Description("The latest assessment per Git source and branch that the caller can currently read.")] ImplementationUpdateSummary[] LatestUpdates);

/// <summary>
/// Identifies one active place where the workspace requirement applies.
/// </summary>
public sealed record RequirementApplicability(
    [property: Description("ID of the context that owns the step.")] string DomainId,
    [property: Description("The step that uses the requirement.")] ProcessStepDetail Step,
    [property: Description("The latest assessment per Git source and branch that the caller can currently read.")] ImplementationUpdateSummary[] LatestUpdates);

/// <summary>
/// Keeps the shared wording and the steps that currently adopt it together.
/// </summary>
public sealed record RequirementTrace(
    [property: Description("The requirement with its current wording.")] RequirementDetail Requirement,
    [property: Description("Every active step that uses the requirement.")] RequirementApplicability[] Steps,
    [property: Description("True when a provider could not be checked, so evidence or work items from it are left out.")] bool EvidenceUnavailable,
    [property: Description("Work items linked to the requirement.")] WorkItemLinkDetail[] WorkItems);
