using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace Epic.Designer.Contracts;

/// <summary>
/// Makes starting facts explicit without treating assumptions as confirmed facts.
/// </summary>
/// <param name="Preconditions">Facts that are true before the scenario starts, one per entry, at most 200 entries.</param>
/// <param name="Assumptions">Things taken as true but not yet confirmed, one per entry, at most 200 entries.</param>
public sealed record ScenarioStartingFacts(string[] Preconditions, string[] Assumptions);

/// <summary>
/// Retains the narrative viewed by the scenario participant.
/// </summary>
/// <param name="Participant">The person or system that carries out the scenario. Required.</param>
/// <param name="Trigger">The event that starts the scenario. Required.</param>
/// <param name="InformationUsed">Information the participant uses, one item per entry, at most 200 entries.</param>
/// <param name="Actions">What the participant does, in order, one action per entry, at most 200 entries.</param>
public sealed record ScenarioInteraction(
    string Participant,
    string Trigger,
    string[] InformationUsed,
    string[] Actions);

/// <summary>
/// Captures a named alternative and any remaining decision.
/// </summary>
/// <param name="Title">Short name of the alternative. Required.</param>
/// <param name="Outcome">What happens in this alternative. Required.</param>
/// <param name="Unresolved">A decision about this alternative that is still open; null when none is.</param>
public sealed record ScenarioOutcome(string Title, string Outcome, string? Unresolved = null);

/// <summary>
/// Associates unanswered business questions with the decisions they block.
/// </summary>
/// <param name="Question">The business question that is not yet answered. Required.</param>
/// <param name="Blocks">The decision that waits for the answer. Required.</param>
public sealed record ScenarioQuestion(string Question, string Blocks);

/// <summary>
/// Retains the placement of a scenario within its context's process catalogue.
/// </summary>
/// <param name="Section">Title of the catalogue section, at most 200 characters. Empty files the scenario in the unnamed section.</param>
/// <param name="Group">Group inside the section, at most 200 characters; null or empty for none. A group needs a named section.</param>
/// <param name="SectionOrder">Order of the section in the catalogue, from 0. Every scenario of a section carries the same value; the unnamed section always sorts last.</param>
/// <param name="Position">Position of the scenario in its section, from 0.</param>
/// <param name="IsGroupOverview">True when the scenario is the overview of its group; a group has at most one.</param>
public sealed record ScenarioPlacement(
    string Section,
    string? Group,
    [property: Range(0, int.MaxValue)] int SectionOrder,
    [property: Range(0, int.MaxValue)] int Position,
    bool IsGroupOverview = false);

/// <summary>
/// Carries the authored scenario details, including optional Mermaid source for decision paths.
/// </summary>
/// <param name="BusinessPurpose">Why the business needs this scenario. Required.</param>
/// <param name="StartingFacts">What holds before the scenario starts.</param>
/// <param name="Interaction">Who acts, what starts it and what they do.</param>
/// <param name="SuccessfulOutcome">What is true when the scenario succeeds, one statement per entry, at most 200 entries.</param>
/// <param name="AlternativeOutcomes">Named alternatives to the successful outcome, at most 200.</param>
/// <param name="OpenQuestions">Business questions not yet answered, at most 200.</param>
/// <param name="SourceSections">Where the scenario comes from, such as the sections of a source document. Empty for none.</param>
/// <param name="Placement">Where the scenario appears in the catalogue; null leaves it unfiled.</param>
/// <param name="ProcessDiagram">Mermaid flowchart source for the decision paths; null or empty for none.</param>
public sealed record ScenarioNarrative(
    string BusinessPurpose,
    ScenarioStartingFacts StartingFacts,
    ScenarioInteraction Interaction,
    string[] SuccessfulOutcome,
    ScenarioOutcome[] AlternativeOutcomes,
    ScenarioQuestion[] OpenQuestions,
    string SourceSections,
    ScenarioPlacement? Placement = null,
    string? ProcessDiagram = null);

/// <summary>
/// Saves a stable scenario ID in one workspace and domain.
/// </summary>
/// <param name="WorkspaceId">ID of the workspace.</param>
/// <param name="DomainId">ID of the context.</param>
/// <param name="Id">Stable scenario ID chosen by the author, such as accept-order, at most 200 characters. An existing ID edits that scenario.</param>
/// <param name="Title">Title of the scenario, at most 500 characters.</param>
/// <param name="Narrative">The authored scenario content.</param>
/// <param name="ExpectedVersion">Version of the scenario as last read. Required when editing; omit when creating.</param>
/// <param name="NewProcessFlowId">A new, unused flow ID (UUID) to create a root flow for a scenario that has none and attach it in the same save; omit to leave the flow unchanged.</param>
public sealed record SaveScenario(
    Guid WorkspaceId,
    string DomainId,
    string Id,
    string Title,
    ScenarioNarrative Narrative,
    long? ExpectedVersion = null,
    Guid? NewProcessFlowId = null);

/// <summary>
/// Orders one section from a complete versioned snapshot. An empty section selects ungrouped, unfiled scenarios.
/// </summary>
/// <param name="WorkspaceId">ID of the workspace.</param>
/// <param name="DomainId">ID of the context.</param>
/// <param name="Section">Title of the section to reorder; empty selects the unnamed section.</param>
/// <param name="Order">Every current scenario of the section, once, in the new order. Scenarios of one group must stay next to each other.</param>
public sealed record ReorderScenarios(Guid WorkspaceId, string DomainId, string Section, ScenarioOrderItem[] Order);

/// <summary>
/// Identifies a scenario and its version at the time the order was read.
/// </summary>
/// <param name="Id">Scenario ID.</param>
/// <param name="ExpectedVersion">Version of the scenario as last read.</param>
public sealed record ScenarioOrderItem(
    string Id,
    [property: JsonRequired] long ExpectedVersion);

/// <summary>
/// Changes which root flow appears with a scenario.
/// </summary>
/// <param name="WorkspaceId">ID of the workspace.</param>
/// <param name="DomainId">ID of the context.</param>
/// <param name="ScenarioId">Scenario ID.</param>
/// <param name="ProcessFlowId">ID of a root flow of the same context, or null to clear the scenario's flow. Always send the member.</param>
/// <param name="ExpectedVersion">Version of the scenario as last read.</param>
public sealed record SetScenarioFlow(
    Guid WorkspaceId,
    string DomainId,
    string ScenarioId,
    [property: JsonRequired] Guid? ProcessFlowId,
    [property: JsonRequired] long ExpectedVersion);

/// <summary>
/// Keeps the scenario narrative and the root flow reference together for navigation.
/// </summary>
/// <param name="WorkspaceId">ID of the workspace that owns the scenario.</param>
/// <param name="DomainId">ID of the context that owns the scenario.</param>
/// <param name="Id">Stable scenario ID.</param>
/// <param name="Title">Title of the scenario.</param>
/// <param name="Narrative">The authored scenario content.</param>
/// <param name="ProcessFlowId">ID of the scenario's root flow; null when it has none.</param>
/// <param name="Version">Current version.</param>
public sealed record ScenarioDetail(
    Guid WorkspaceId,
    string DomainId,
    string Id,
    string Title,
    ScenarioNarrative Narrative,
    Guid? ProcessFlowId,
    long Version);

/// <summary>
/// Retains flow order and step ownership through an optimistic structure edit.
/// </summary>
/// <param name="WorkspaceId">ID of the workspace.</param>
/// <param name="DomainId">ID of the context.</param>
/// <param name="Id">Flow ID (UUID). An existing ID edits that flow; a new UUID creates one.</param>
/// <param name="Name">Name of the flow.</param>
/// <param name="ParentFlowId">ID of the parent flow; null for a root flow.</param>
/// <param name="Position">Position among the parent's steps and child flows, from 0; null for a root flow. Positions under one parent are distinct.</param>
/// <param name="ExpectedVersion">Structure version of the flow as last read. Required when editing; omit when creating.</param>
/// <param name="ExpectedParentVersion">Structure version of the new parent flow. Required when the flow moves to it or changes position under it.</param>
/// <param name="ExpectedPreviousParentVersion">Structure version of the parent the flow leaves. Required when the flow moves away from a parent.</param>
/// <param name="Steps">Steps to create, edit or retire in this flow; steps not listed stay as they are. Null or empty changes no step.</param>
/// <param name="ChildPositions">New positions for direct child flows; children not listed keep theirs. Null or empty moves none.</param>
public sealed record SaveProcessFlow(
    Guid WorkspaceId,
    string DomainId,
    Guid Id,
    string Name,
    Guid? ParentFlowId,
    [property: Range(0, int.MaxValue)] int? Position,
    long? ExpectedVersion = null,
    long? ExpectedParentVersion = null,
    long? ExpectedPreviousParentVersion = null,
    ProcessStepInput[]? Steps = null,
    ChildFlowPositionInput[]? ChildPositions = null);

/// <summary>
/// Reorders a child alongside its parent's directly owned steps.
/// </summary>
/// <param name="Id">ID of a direct child flow.</param>
/// <param name="Position">New position among the parent's steps and child flows, from 0.</param>
/// <param name="ExpectedVersion">Structure version of the child flow as last read.</param>
public sealed record ChildFlowPositionInput(
    Guid Id,
    [property: JsonRequired]
    [property: Range(0, int.MaxValue)] int Position,
    [property: JsonRequired] long ExpectedVersion);

/// <summary>
/// Edits one step by its stable ID or retires that step while retaining its trace.
/// </summary>
/// <param name="Id">Step ID (UUID). An existing ID edits that step; a new UUID creates one. A step cannot move to another flow.</param>
/// <param name="Label">Short label of the step.</param>
/// <param name="Description">What happens in the step. Requirements and evidence are reviewed against this wording.</param>
/// <param name="Position">Position among the flow's steps and child flows, from 0. Active steps and child flows need distinct positions.</param>
/// <param name="Retire">True retires the step: it leaves the flow but keeps its requirements and evidence history. Only an active step can be retired.</param>
public sealed record ProcessStepInput(
    Guid Id,
    string Label,
    string Description,
    [property: Range(0, int.MaxValue)] int Position,
    bool Retire = false);

/// <summary>
/// Identifies a flow and the version of its direct structure.
/// </summary>
/// <param name="Id">Flow ID.</param>
/// <param name="Name">Name of the flow.</param>
/// <param name="ParentFlowId">ID of the parent flow; null for a root flow.</param>
/// <param name="Position">Position under the parent; null for a root flow.</param>
/// <param name="StructureVersion">Version of the flow's direct structure.</param>
public sealed record ProcessFlowDetail(Guid Id, string Name, Guid? ParentFlowId, int? Position, long StructureVersion);

/// <summary>
/// Supplies a step's current wording version for reviews.
/// </summary>
/// <param name="Id">Step ID.</param>
/// <param name="ProcessFlowId">ID of the flow that owns the step.</param>
/// <param name="Label">Short label of the step.</param>
/// <param name="Description">What happens in the step.</param>
/// <param name="Position">Position among the flow's steps and child flows.</param>
/// <param name="RetiredAtUtc">When the step was retired, in UTC; null for an active step.</param>
/// <param name="DescriptionVersion">Hash of the current step wording.</param>
public sealed record ProcessStepDetail(
    Guid Id,
    Guid ProcessFlowId,
    string Label,
    string Description,
    int Position,
    DateTimeOffset? RetiredAtUtc,
    string DescriptionVersion);

/// <summary>
/// Returns the directly owned steps and the sibling positions reserved by child flows.
/// </summary>
/// <param name="Flow">The flow and its structure version.</param>
/// <param name="Steps">The flow's own steps in position order, retired steps included.</param>
/// <param name="DirectChildPositions">Positions taken by the flow's direct child flows, which steps cannot use.</param>
public sealed record ProcessFlowResult(ProcessFlowDetail Flow, ProcessStepDetail[] Steps, int[] DirectChildPositions);

/// <summary>
/// Supports navigation through flat parent and flow IDs so depth does not affect the wire format.
/// </summary>
/// <param name="Scenario">The scenario.</param>
/// <param name="Flows">The scenario's root flow and every flow below it; link them through parentFlowId.</param>
/// <param name="Steps">The active steps of those flows; link them through processFlowId.</param>
/// <param name="Requirements">The requirements linked to those steps, with the latest assessment per Git source and branch.</param>
/// <param name="EvidenceUnavailable">True when a provider could not be checked, so evidence from it is left out.</param>
/// <param name="RequirementWorkItems">Work items linked to each requirement, keyed by requirement ID.</param>
/// <param name="MoreEvidence">True when the storage has more assessments than the trace shows; null when it shows them all.</param>
/// <param name="MoreWorkItems">True when the storage has more work-item links than the trace shows; null when it shows them all.</param>
public sealed record ScenarioTrace(
    ScenarioDetail Scenario,
    ProcessFlowDetail[] Flows,
    ProcessStepDetail[] Steps,
    StepRequirementDetail[] Requirements,
    bool EvidenceUnavailable,
    IReadOnlyDictionary<string, WorkItemLinkDetail[]> RequirementWorkItems,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? MoreEvidence = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? MoreWorkItems = null);
