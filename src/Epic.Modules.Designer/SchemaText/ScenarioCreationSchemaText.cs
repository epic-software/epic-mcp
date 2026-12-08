using Epic.Designer.Contracts;
using Epic.Mcp;
using Scenario = Epic.Designer.Domain.Scenario;

namespace Epic.Modules.Designer.SchemaText;

/// <summary>
/// Describes the scenario creation plan and its model-facing results.
/// </summary>
internal static class ScenarioCreationSchemaText
{
    /// <summary>
    /// Gets the descriptions for each member.
    /// </summary>
    internal static SchemaDescriptions Descriptions { get; } = new()
    {
        { (ScenarioCreationPlan value) => value.WorkspaceId, "ID of the workspace, from designer_workspace_list." },
        { (ScenarioCreationPlan value) => value.DomainId, "ID of the context, from designer_domain_list." },
        { (ScenarioCreationPlan value) => value.Id, $"New stable scenario ID chosen by the author, at most {Scenario.MaximumIdLength} characters. Check designer_scenario_list for existing scenarios." },
        { (ScenarioCreationPlan value) => value.Title, $"Title of the one new catalogue scenario, at most {Scenario.MaximumTitleLength} characters." },
        { (ScenarioCreationPlan value) => value.Narrative, "Authored purpose, starting facts, interaction, outcomes, open questions and catalogue placement. Use the section and positions from designer_scenario_list." },
        { (ScenarioCreationPlan value) => value.RootFlow, "Optional new root flow and subprocesses. Subprocesses belong to this scenario and do not create peer catalogue scenarios." },
        { (ScenarioCreationPlan value) => value.RequirementLinks, "Bindings from existing shared requirement IDs to new step references in this plan." },

        { (ScenarioRootFlowInput value) => value.Reference, "Request-local key for this root flow, unique among the flows in this plan." },
        { (ScenarioRootFlowInput value) => value.Name, "Name of the new root flow." },
        { (ScenarioRootFlowInput value) => value.Steps, "New steps directly owned by the root flow. Their positions share the root's order with direct subprocesses." },
        { (ScenarioRootFlowInput value) => value.Subprocesses, "All new child flows in this plan. Each names its immediate parent by request-local flow reference." },

        { (ScenarioSubprocessInput value) => value.Reference, "Request-local key for this subprocess, unique among the flows in this plan." },
        { (ScenarioSubprocessInput value) => value.ParentReference, "Reference of the immediate parent flow in this plan. Its chain must reach the root." },
        { (ScenarioSubprocessInput value) => value.Name, "Name of the subprocess." },
        { (ScenarioSubprocessInput value) => value.Position, "Position from zero among the parent flow's active steps and child flows. Positions must be distinct." },
        { (ScenarioSubprocessInput value) => value.Steps, "New steps directly owned by this subprocess." },

        { (ScenarioStepInput value) => value.Reference, "Request-local key for this step, unique among all steps in this plan. Use it in requirement links." },
        { (ScenarioStepInput value) => value.Label, "Short label of the new step." },
        { (ScenarioStepInput value) => value.Description, "What happens at this step, including the check that enforces a linked requirement." },
        { (ScenarioStepInput value) => value.Position, "Position from zero among the owning flow's steps and direct subprocesses. Positions must be distinct." },

        { (ScenarioRequirementBinding value) => value.RequirementId, "ID of an existing shared requirement from designer_requirement_list." },
        { (ScenarioRequirementBinding value) => value.StepReference, "Request-local reference of the new step that applies this requirement." },
        { (ScenarioRequirementBinding value) => value.ExpectedDescriptionVersion, "Wording version from designer_scenario_preview or designer_requirement_list. For a reviewed binding, copy the version the person reviewed. Omit for a link made by ID alone." },

        { (ScenarioCreationPreview value) => value.Id, "Proposed catalogue scenario ID." },
        { (ScenarioCreationPreview value) => value.Title, "Proposed scenario title." },
        { (ScenarioCreationPreview value) => value.Narrative, "Validated scenario narrative, including intended placement and open questions." },
        { (ScenarioCreationPreview value) => value.Flows, "Proposed root and subprocesses with their placement and ordered steps." },
        { (ScenarioCreationPreview value) => value.RequirementLinks, "Proposed links and the current requirement wording for each." },
        { (ScenarioFlowPreview value) => value.Reference, "Request-local flow reference." },
        { (ScenarioFlowPreview value) => value.ParentReference, "Request-local parent reference, or null for the root." },
        { (ScenarioFlowPreview value) => value.Name, "Validated flow name." },
        { (ScenarioFlowPreview value) => value.Position, "Position among the parent's steps and subprocesses, or null for the root." },
        { (ScenarioFlowPreview value) => value.Steps, "Proposed direct steps in order." },
        { (ScenarioBindingPreview value) => value.StepReference, "Request-local reference of the step that would adopt the requirement." },
        { (ScenarioBindingPreview value) => value.Requirement, "Current shared requirement and wording version." },

        { (ScenarioCreationReceipt value) => value.Scenario, "Original committed scenario with its version, placement and root flow ID." },
        { (ScenarioCreationReceipt value) => value.Flows, "Request-local references mapped to the created flow IDs." },
        { (ScenarioCreationReceipt value) => value.Steps, "Request-local references mapped to the created step IDs." },
        { (ScenarioCreationReceipt value) => value.RequirementLinks, "Committed step and requirement bindings." },
        { (ScenarioCreationIdentity value) => value.Reference, "Reference from the creation request." },
        { (ScenarioCreationIdentity value) => value.Id, "Persisted Designer ID." }
    };
}
