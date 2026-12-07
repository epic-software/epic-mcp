using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace Epic.Designer.Contracts;

/// <summary>
/// Makes starting facts explicit without treating assumptions as confirmed facts.
/// </summary>
/// <remarks>
/// The member descriptions are what a model reads in the input and output schemas of the tools that carry this record.
/// </remarks>
public sealed record ScenarioStartingFacts(
    [property: Description("Facts that are true before the scenario starts, one per entry, at most 200 entries.")] string[] Preconditions,
    [property: Description("Things taken as true but not yet confirmed, one per entry, at most 200 entries.")] string[] Assumptions);

/// <summary>
/// Retains the narrative viewed by the scenario participant.
/// </summary>
public sealed record ScenarioInteraction(
    [property: Description("The person or system that carries out the scenario. Required.")] string Participant,
    [property: Description("The event that starts the scenario. Required.")] string Trigger,
    [property: Description("Information the participant uses, one item per entry, at most 200 entries.")] string[] InformationUsed,
    [property: Description("What the participant does, in order, one action per entry, at most 200 entries.")] string[] Actions);

/// <summary>
/// Captures a named alternative and any remaining decision.
/// </summary>
public sealed record ScenarioOutcome(
    [property: Description("Short name of the alternative. Required.")] string Title,
    [property: Description("What happens in this alternative. Required.")] string Outcome,
    [property: Description("A decision about this alternative that is still open; null when none is.")] string? Unresolved = null);

/// <summary>
/// Associates unanswered business questions with the decisions they block.
/// </summary>
public sealed record ScenarioQuestion(
    [property: Description("The business question that is not yet answered. Required.")] string Question,
    [property: Description("The decision that waits for the answer. Required.")] string Blocks);

/// <summary>
/// Retains the placement of a scenario within its context's process catalogue.
/// </summary>
public sealed record ScenarioPlacement(
    [property: Description("Title of the catalogue section, at most 200 characters. Empty files the scenario in the unnamed section.")] string Section,
    [property: Description("Group inside the section, at most 200 characters; null or empty for none. A group needs a named section.")] string? Group,
    [property: Description("Order of the section in the catalogue, from 0. Every scenario of a section carries the same value; the unnamed section always sorts last.")]
    [property: Range(0, int.MaxValue)] int SectionOrder,
    [property: Description("Position of the scenario in its section, from 0.")]
    [property: Range(0, int.MaxValue)] int Position,
    [property: Description("True when the scenario is the overview of its group; a group has at most one.")] bool IsGroupOverview = false);

/// <summary>
/// Carries the authored scenario details, including optional Mermaid source for decision paths.
/// </summary>
public sealed record ScenarioNarrative(
    [property: Description("Why the business needs this scenario. Required.")] string BusinessPurpose,
    [property: Description("What holds before the scenario starts.")] ScenarioStartingFacts StartingFacts,
    [property: Description("Who acts, what starts it and what they do.")] ScenarioInteraction Interaction,
    [property: Description("What is true when the scenario succeeds, one statement per entry, at most 200 entries.")] string[] SuccessfulOutcome,
    [property: Description("Named alternatives to the successful outcome, at most 200.")] ScenarioOutcome[] AlternativeOutcomes,
    [property: Description("Business questions not yet answered, at most 200.")] ScenarioQuestion[] OpenQuestions,
    [property: Description("Where the scenario comes from, such as the sections of a source document. Empty for none.")] string SourceSections,
    [property: Description("Where the scenario appears in the catalogue; null leaves it unfiled.")] ScenarioPlacement? Placement = null,
    [property: Description("Mermaid flowchart source for the decision paths; null or empty for none.")] string? ProcessDiagram = null);

/// <summary>
/// Saves a stable scenario ID in one workspace and domain.
/// </summary>
public sealed record SaveScenario(
    [property: Description("ID of the workspace, from designer_workspace_list.")] Guid WorkspaceId,
    [property: Description("ID of the context, from designer_domain_list.")] string DomainId,
    [property: Description("Stable scenario ID chosen by the author, such as accept-order, at most 200 characters. An existing ID edits that scenario.")] string Id,
    [property: Description("Title of the scenario, at most 500 characters.")] string Title,
    [property: Description("The authored scenario content.")] ScenarioNarrative Narrative,
    [property: Description("Version of the scenario as last read from designer_scenario_list. Required when editing; omit when creating.")] long? ExpectedVersion = null,
    [property: Description("A new, unused flow ID (UUID) to create a root flow for a scenario that has none and attach it in the same save; omit to leave the flow unchanged.")]
    Guid? NewProcessFlowId = null);

/// <summary>
/// Orders one section from a complete versioned snapshot. An empty section selects ungrouped, unfiled scenarios.
/// </summary>
public sealed record ReorderScenarios(
    [property: Description("ID of the workspace, from designer_workspace_list.")] Guid WorkspaceId,
    [property: Description("ID of the context, from designer_domain_list.")] string DomainId,
    [property: Description("Title of the section to reorder; empty selects the unnamed section.")] string Section,
    [property: Description("Every current scenario of the section, once, in the new order. Scenarios of one group must stay next to each other.")]
    ScenarioOrderItem[] Order);

/// <summary>
/// Identifies a scenario and its version at the time the order was read.
/// </summary>
public sealed record ScenarioOrderItem(
    [property: Description("Scenario ID, from designer_scenario_list.")] string Id,
    [property: Description("Version of the scenario as last read from designer_scenario_list.")][property: JsonRequired] long ExpectedVersion);

/// <summary>
/// Changes which root flow appears with a scenario.
/// </summary>
public sealed record SetScenarioFlow(
    [property: Description("ID of the workspace, from designer_workspace_list.")] Guid WorkspaceId,
    [property: Description("ID of the context, from designer_domain_list.")] string DomainId,
    [property: Description("Scenario ID, from designer_scenario_list.")] string ScenarioId,
    [property: Description("ID of a root flow of the same context, from designer_flow_list, or null to clear the scenario's flow. Always send the member.")]
    [property: JsonRequired] Guid? ProcessFlowId,
    [property: Description("Version of the scenario as last read from designer_scenario_list.")][property: JsonRequired] long ExpectedVersion);

/// <summary>
/// Keeps the scenario narrative and the root flow reference together for navigation.
/// </summary>
public sealed record ScenarioDetail(
    [property: Description("ID of the workspace that owns the scenario.")] Guid WorkspaceId,
    [property: Description("ID of the context that owns the scenario.")] string DomainId,
    [property: Description("Stable scenario ID. Pass it as scenarioId to other Designer tools.")] string Id,
    [property: Description("Title of the scenario.")] string Title,
    [property: Description("The authored scenario content.")] ScenarioNarrative Narrative,
    [property: Description("ID of the scenario's root flow; null when it has none.")] Guid? ProcessFlowId,
    [property: Description("Current version. Pass it as expectedVersion to edit, reorder or reassign the scenario.")] long Version);

/// <summary>
/// Retains flow order and step ownership through an optimistic structure edit.
/// </summary>
public sealed record SaveProcessFlow(
    [property: Description("ID of the workspace, from designer_workspace_list.")] Guid WorkspaceId,
    [property: Description("ID of the context, from designer_domain_list.")] string DomainId,
    [property: Description("Flow ID (UUID). An existing ID edits that flow; a new UUID creates one.")] Guid Id,
    [property: Description("Name of the flow.")] string Name,
    [property: Description("ID of the parent flow, from designer_flow_list; null for a root flow.")] Guid? ParentFlowId,
    [property: Description("Position among the parent's steps and child flows, from 0; null for a root flow. Positions under one parent are distinct.")]
    [property: Range(0, int.MaxValue)] int? Position,
    [property: Description("Structure version of the flow as last read from designer_flow_read. Required when editing; omit when creating.")] long? ExpectedVersion = null,
    [property: Description("Structure version of the new parent flow. Required when the flow moves to it or changes position under it.")] long? ExpectedParentVersion = null,
    [property: Description("Structure version of the parent the flow leaves. Required when the flow moves away from a parent.")] long? ExpectedPreviousParentVersion = null,
    [property: Description("Steps to create, edit or retire in this flow; steps not listed stay as they are. Null or empty changes no step.")] ProcessStepInput[]? Steps = null,
    [property: Description("New positions for direct child flows; children not listed keep theirs. Null or empty moves none.")] ChildFlowPositionInput[]? ChildPositions = null);

/// <summary>
/// Reorders a child alongside its parent's directly owned steps.
/// </summary>
public sealed record ChildFlowPositionInput(
    [property: Description("ID of a direct child flow, from designer_flow_list.")] Guid Id,
    [property: Description("New position among the parent's steps and child flows, from 0.")][property: JsonRequired]
    [property: Range(0, int.MaxValue)] int Position,
    [property: Description("Structure version of the child flow as last read.")][property: JsonRequired] long ExpectedVersion);

/// <summary>
/// Edits one step by its stable ID or retires that step while retaining its trace.
/// </summary>
public sealed record ProcessStepInput(
    [property: Description("Step ID (UUID). An existing ID edits that step; a new UUID creates one. A step cannot move to another flow.")] Guid Id,
    [property: Description("Short label of the step.")] string Label,
    [property: Description("What happens in the step. Requirements and evidence are reviewed against this wording.")] string Description,
    [property: Description("Position among the flow's steps and child flows, from 0. Active steps and child flows need distinct positions.")]
    [property: Range(0, int.MaxValue)] int Position,
    [property: Description("True retires the step: it leaves the flow but keeps its requirements and evidence history. Only an active step can be retired.")]
    bool Retire = false);

/// <summary>
/// Identifies a flow and the version of its direct structure.
/// </summary>
public sealed record ProcessFlowDetail(
    [property: Description("Flow ID. Pass it as flowId or parentFlowId.")] Guid Id,
    [property: Description("Name of the flow.")] string Name,
    [property: Description("ID of the parent flow; null for a root flow.")] Guid? ParentFlowId,
    [property: Description("Position under the parent; null for a root flow.")] int? Position,
    [property: Description("Version of the flow's direct structure. Pass it as expectedVersion, expectedParentVersion or expectedPreviousParentVersion.")] long StructureVersion);

/// <summary>
/// Supplies a step's current wording version for reviews.
/// </summary>
public sealed record ProcessStepDetail(
    [property: Description("Step ID. Pass it as stepId to requirement and evidence tools.")] Guid Id,
    [property: Description("ID of the flow that owns the step.")] Guid ProcessFlowId,
    [property: Description("Short label of the step.")] string Label,
    [property: Description("What happens in the step.")] string Description,
    [property: Description("Position among the flow's steps and child flows.")] int Position,
    [property: Description("When the step was retired, in UTC; null for an active step.")] DateTimeOffset? RetiredAtUtc,
    [property: Description("Hash of the current step wording. Pass it as expectedStepVersion when recording implementation evidence.")] string DescriptionVersion);

/// <summary>
/// Returns the directly owned steps and the sibling positions reserved by child flows.
/// </summary>
public sealed record ProcessFlowResult(
    [property: Description("The flow and its structure version.")] ProcessFlowDetail Flow,
    [property: Description("The flow's own steps in position order, retired steps included.")] ProcessStepDetail[] Steps,
    [property: Description("Positions taken by the flow's direct child flows, which steps cannot use.")] int[] DirectChildPositions);

/// <summary>
/// Supports navigation through flat parent and flow IDs so depth does not affect the wire format.
/// </summary>
public sealed record ScenarioTrace(
    [property: Description("The scenario.")] ScenarioDetail Scenario,
    [property: Description("The scenario's root flow and every flow below it; link them through parentFlowId.")] ProcessFlowDetail[] Flows,
    [property: Description("The active steps of those flows; link them through processFlowId.")] ProcessStepDetail[] Steps,
    [property: Description("The requirements linked to those steps, with the latest assessment per Git source and branch.")] StepRequirementDetail[] Requirements,
    [property: Description("True when a provider could not be checked, so evidence from it is left out.")] bool EvidenceUnavailable,
    [property: Description("Work items linked to each requirement, keyed by requirement ID.")] IReadOnlyDictionary<string, WorkItemLinkDetail[]> RequirementWorkItems);
