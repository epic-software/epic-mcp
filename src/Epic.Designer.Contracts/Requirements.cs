namespace Epic.Designer.Contracts;

/// <summary>
/// Reuses a workspace requirement or creates its wording atomically with the first link.
/// </summary>
public sealed record LinkStepRequirement(Guid WorkspaceId, Guid StepId, string RequirementId, string? Description = null);

/// <summary>
/// Changes the shared wording only when the caller has the current wording version.
/// </summary>
public sealed record EditRequirement(Guid WorkspaceId, string RequirementId, string Description, string ExpectedVersion);

/// <summary>
/// Supplies the current requirement wording and its edit precondition.
/// </summary>
public sealed record RequirementDetail(string Id, string Description, string DescriptionVersion);

/// <summary>
/// Confirms the effective association and current requirement wording after linking a step.
/// </summary>
public sealed record StepRequirementLinkReceipt(Guid StepId, RequirementDetail Requirement);
