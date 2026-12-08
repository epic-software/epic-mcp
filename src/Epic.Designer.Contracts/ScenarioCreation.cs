using System.Text.Json.Serialization;

namespace Epic.Designer.Contracts;

/// <summary>
/// Describes one new catalogue scenario and the structure to create with it.
/// </summary>
public sealed record ScenarioCreationPlan(Guid WorkspaceId, string DomainId, string Id, string Title, ScenarioNarrative Narrative,
    ScenarioRootFlowInput? RootFlow = null, ScenarioRequirementBinding[]? RequirementLinks = null);

/// <summary>
/// Describes a new root and its subprocesses. Subprocess parents refer to flows in this request.
/// </summary>
public sealed record ScenarioRootFlowInput(string Reference, string Name, ScenarioStepInput[]? Steps = null,
    ScenarioSubprocessInput[]? Subprocesses = null);

/// <summary>
/// Places a new subprocess among its parent's steps and other subprocesses.
/// </summary>
public sealed record ScenarioSubprocessInput(string Reference, string ParentReference, string Name,
    [property: JsonRequired] int Position, ScenarioStepInput[]? Steps = null);

/// <summary>
/// Describes a new step with a reference other parts of the request can use.
/// </summary>
public sealed record ScenarioStepInput(string Reference, string Label, string Description, [property: JsonRequired] int Position);

/// <summary>
/// Applies a retained requirement to a particular new step, optionally guarding its reviewed wording.
/// </summary>
public sealed record ScenarioRequirementBinding(string RequirementId, string StepReference, string? ExpectedDescriptionVersion = null);

/// <summary>
/// Shows a validated scenario as it would be stored, without allocating durable identities.
/// </summary>
public sealed record ScenarioCreationPreview(string Id, string Title, ScenarioNarrative Narrative,
    ScenarioFlowPreview[] Flows, ScenarioBindingPreview[] RequirementLinks);

/// <summary>
/// Shows the proposed flow, its place in the hierarchy and its directly owned steps.
/// </summary>
public sealed record ScenarioFlowPreview(string Reference, string? ParentReference, string Name, int? Position,
    ScenarioStepInput[] Steps);

/// <summary>
/// Shows the normalized requirement and the new step that would adopt it.
/// </summary>
public sealed record ScenarioBindingPreview(string StepReference, RequirementDetail Requirement);

/// <summary>
/// Maps a reference supplied with the creation request to a saved identity.
/// </summary>
public sealed record ScenarioCreationIdentity(string Reference, Guid Id);

/// <summary>
/// Returns the original committed catalogue entry and the identities and links created with it.
/// </summary>
public sealed record ScenarioCreationReceipt(ScenarioDetail Scenario, ScenarioCreationIdentity[] Flows,
    ScenarioCreationIdentity[] Steps, StepRequirementLinkReceipt[] RequirementLinks);
