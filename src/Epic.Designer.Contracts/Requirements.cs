using System.Text.Json.Serialization;

namespace Epic.Designer.Contracts;

/// <summary>
/// Reuses a workspace requirement or creates its wording atomically with the first link.
/// </summary>
/// <param name="WorkspaceId">ID of the workspace.</param>
/// <param name="StepId">ID of an active step.</param>
/// <param name="RequirementId">Requirement ID, such as REQ-01, at most 200 characters; letter case is ignored. An ID reuses that requirement.</param>
/// <param name="Description">Wording of a new requirement. Required when the ID is new; for an existing ID omit it or repeat its exact wording.</param>
public sealed record LinkStepRequirement(
    Guid WorkspaceId,
    Guid StepId,
    string RequirementId,
    string? Description = null);

/// <summary>
/// Changes the shared wording only when the caller has the current wording version.
/// </summary>
/// <param name="WorkspaceId">ID of the workspace.</param>
/// <param name="RequirementId">Requirement ID.</param>
/// <param name="Description">The new wording. Every step that uses the requirement shares it.</param>
/// <param name="ExpectedVersion">Wording version as last read.</param>
public sealed record EditRequirement(
    Guid WorkspaceId,
    string RequirementId,
    string Description,
    string ExpectedVersion);

/// <summary>
/// Supplies the current requirement wording and its edit precondition.
/// </summary>
/// <param name="Id">Requirement ID, in upper case.</param>
/// <param name="Description">Current wording of the requirement.</param>
/// <param name="DescriptionVersion">Hash of the current wording.</param>
public sealed record RequirementDetail(string Id, string Description, string DescriptionVersion);

/// <summary>
/// Confirms the effective association and current requirement wording after linking a step.
/// </summary>
/// <param name="StepId">ID of the linked step.</param>
/// <param name="Requirement">The requirement with its current wording.</param>
public sealed record StepRequirementLinkReceipt(Guid StepId, RequirementDetail Requirement);

/// <summary>
/// Exposes a retained association and the latest authorized assessment for each Git source and ref.
/// </summary>
/// <param name="StepId">ID of the step.</param>
/// <param name="Requirement">The requirement with its current wording.</param>
/// <param name="UnlinkedAtUtc">When the requirement was unlinked from the step, in UTC; null while it is linked.</param>
/// <param name="LatestUpdates">The latest assessment per Git source and branch that the caller can currently read.</param>
public sealed record StepRequirementDetail(
    Guid StepId,
    RequirementDetail Requirement,
    DateTimeOffset? UnlinkedAtUtc,
    ImplementationUpdateSummary[] LatestUpdates);

/// <summary>
/// Identifies one active place where the workspace requirement applies.
/// </summary>
/// <param name="DomainId">ID of the context that owns the step.</param>
/// <param name="Step">The step that uses the requirement.</param>
/// <param name="LatestUpdates">The latest assessment per Git source and branch that the caller can currently read.</param>
public sealed record RequirementApplicability(
    string DomainId,
    ProcessStepDetail Step,
    ImplementationUpdateSummary[] LatestUpdates);

/// <summary>
/// Keeps the shared wording and the steps that currently adopt it together.
/// </summary>
/// <param name="Requirement">The requirement with its current wording.</param>
/// <param name="Steps">Every active step that uses the requirement.</param>
/// <param name="EvidenceUnavailable">True when a provider could not be checked, so evidence or work items from it are left out.</param>
/// <param name="WorkItems">Work items linked to the requirement.</param>
/// <param name="MoreEvidence">True when the storage has more assessments than the trace shows; null when it shows them all.</param>
/// <param name="MoreWorkItems">True when the storage has more work-item links than the trace shows; null when it shows them all.</param>
public sealed record RequirementTrace(
    RequirementDetail Requirement,
    RequirementApplicability[] Steps,
    bool EvidenceUnavailable,
    WorkItemLinkDetail[] WorkItems,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? MoreEvidence = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? MoreWorkItems = null);
