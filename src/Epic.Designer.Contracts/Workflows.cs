using System.Text.Json.Serialization;

namespace Epic.Designer.Contracts;

/// <summary>
/// Makes starting facts explicit without treating assumptions as confirmed facts.
/// </summary>
public sealed record ScenarioStartingFacts(string[] Preconditions, string[] Assumptions);

/// <summary>
/// Retains the narrative viewed by the scenario participant.
/// </summary>
public sealed record ScenarioInteraction(string Participant, string Trigger, string[] InformationUsed, string[] Actions);

/// <summary>
/// Captures a named alternative and any remaining decision.
/// </summary>
public sealed record ScenarioOutcome(string Title, string Outcome, string? Unresolved = null);

/// <summary>
/// Associates unanswered business questions with the decisions they block.
/// </summary>
public sealed record ScenarioQuestion(string Question, string Blocks);

/// <summary>
/// Retains the placement of a scenario within its context's process catalogue.
/// </summary>
public sealed record ScenarioPlacement(string Section, string? Group, int SectionOrder, int Position, bool IsGroupOverview = false);

/// <summary>
/// Carries the authored scenario details, including optional Mermaid source for decision paths.
/// </summary>
public sealed record ScenarioNarrative(string BusinessPurpose, ScenarioStartingFacts StartingFacts,
    ScenarioInteraction Interaction, string[] SuccessfulOutcome, ScenarioOutcome[] AlternativeOutcomes,
    ScenarioQuestion[] OpenQuestions, string SourceSections, ScenarioPlacement? Placement = null, string? ProcessDiagram = null);

/// <summary>
/// Saves a stable scenario ID in one workspace and domain.
/// </summary>
public sealed record SaveScenario(Guid WorkspaceId, string DomainId, string Id, string Title, ScenarioNarrative Narrative,
    long? ExpectedVersion = null, Guid? NewProcessFlowId = null);

/// <summary>
/// Orders one section from a complete versioned snapshot. An empty section selects ungrouped, unfiled scenarios.
/// </summary>
public sealed record ReorderScenarios(Guid WorkspaceId, string DomainId, string Section, ScenarioOrderItem[] Order);

/// <summary>
/// Identifies a scenario and its version at the time the order was read.
/// </summary>
public sealed record ScenarioOrderItem(string Id, [property: JsonRequired] long ExpectedVersion);

/// <summary>
/// Changes which root flow appears with a scenario.
/// </summary>
public sealed record SetScenarioFlow(Guid WorkspaceId, string DomainId, string ScenarioId, [property: JsonRequired] Guid? ProcessFlowId,
    [property: JsonRequired] long ExpectedVersion);

/// <summary>
/// Keeps the scenario narrative and the root flow reference together for navigation.
/// </summary>
public sealed record ScenarioDetail(Guid WorkspaceId, string DomainId, string Id, string Title, ScenarioNarrative Narrative,
    Guid? ProcessFlowId, long Version);

/// <summary>
/// Retains flow order and step ownership through an optimistic structure edit.
/// </summary>
public sealed record SaveProcessFlow(Guid WorkspaceId, string DomainId, Guid Id, string Name, Guid? ParentFlowId,
    int? Position, long? ExpectedVersion = null, long? ExpectedParentVersion = null,
    long? ExpectedPreviousParentVersion = null, ProcessStepInput[]? Steps = null, ChildFlowPositionInput[]? ChildPositions = null);

/// <summary>
/// Reorders a child alongside its parent's directly owned steps.
/// </summary>
public sealed record ChildFlowPositionInput(Guid Id, [property: JsonRequired] int Position, [property: JsonRequired] long ExpectedVersion);

/// <summary>
/// Edits one step by its stable ID or retires that step while retaining its trace.
/// </summary>
public sealed record ProcessStepInput(Guid Id, string Label, string Description, int Position, bool Retire = false);

/// <summary>
/// Identifies a flow and the version of its direct structure.
/// </summary>
public sealed record ProcessFlowDetail(Guid Id, string Name, Guid? ParentFlowId, int? Position, long StructureVersion);

/// <summary>
/// Supplies a step's current wording version for reviews.
/// </summary>
public sealed record ProcessStepDetail(Guid Id, Guid ProcessFlowId, string Label, string Description, int Position,
    DateTimeOffset? RetiredAtUtc, string DescriptionVersion);

/// <summary>
/// Returns the directly owned steps and the sibling positions reserved by child flows.
/// </summary>
public sealed record ProcessFlowResult(ProcessFlowDetail Flow, ProcessStepDetail[] Steps, int[] DirectChildPositions);

/// <summary>
/// Supports navigation through flat parent and flow IDs so depth does not affect the wire format.
/// </summary>
public sealed record ScenarioTrace(ScenarioDetail Scenario, ProcessFlowDetail[] Flows, ProcessStepDetail[] Steps,
    StepRequirementDetail[] Requirements, bool EvidenceUnavailable, IReadOnlyDictionary<string, WorkItemLinkDetail[]> RequirementWorkItems);
