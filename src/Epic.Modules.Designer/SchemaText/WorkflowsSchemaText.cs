using Epic.Designer.Contracts;
using Epic.Mcp;
using Scenario = Epic.Designer.Domain.Scenario;

namespace Epic.Modules.Designer.SchemaText;

/// <summary>
/// Holds what a model reads for the members of the records in <c>Epic.Designer.Contracts/Workflows.cs</c>.
/// </summary>
internal static class WorkflowsSchemaText
{
    /// <summary>
    /// Gets the text per member.
    /// </summary>
    internal static SchemaDescriptions Descriptions { get; } = new()
    {
        { (ScenarioStartingFacts value) => value.Preconditions, "Facts that are true before the scenario starts, one per entry, at most 200 entries." },
        { (ScenarioStartingFacts value) => value.Assumptions, "Things taken as true but not yet confirmed, one per entry, at most 200 entries." },

        { (ScenarioInteraction value) => value.Participant, "The person or system that carries out the scenario. Required." },
        { (ScenarioInteraction value) => value.Trigger, "The event that starts the scenario. Required." },
        { (ScenarioInteraction value) => value.InformationUsed, "Information the participant uses, one item per entry, at most 200 entries." },
        { (ScenarioInteraction value) => value.Actions, "What the participant does, in order, one action per entry, at most 200 entries." },

        { (ScenarioOutcome value) => value.Title, "Short name of the alternative. Required." },
        { (ScenarioOutcome value) => value.Outcome, "What happens in this alternative. Required." },
        { (ScenarioOutcome value) => value.Unresolved, "A decision about this alternative that is still open; null when none is." },

        { (ScenarioQuestion value) => value.Question, "The business question that is not yet answered. Required." },
        { (ScenarioQuestion value) => value.Blocks, "The decision that waits for the answer. Required." },

        { (ScenarioPlacement value) => value.Section, "Title of the catalogue section, at most 200 characters. Empty files the scenario in the unnamed section." },
        { (ScenarioPlacement value) => value.Group, "Group inside the section, at most 200 characters; null or empty for none. A group needs a named section." },
        { (ScenarioPlacement value) => value.SectionOrder, "Order of the section in the catalogue, from 0. Every scenario of a section carries the same value; the unnamed section always sorts last." },
        { (ScenarioPlacement value) => value.Position, "Position of the scenario in its section, from 0." },
        { (ScenarioPlacement value) => value.IsGroupOverview, "True when the scenario is the overview of its group; a group has at most one." },

        { (ScenarioNarrative value) => value.BusinessPurpose, "Why the business needs this scenario. Required." },
        { (ScenarioNarrative value) => value.StartingFacts, "What holds before the scenario starts." },
        { (ScenarioNarrative value) => value.Interaction, "Who acts, what starts it and what they do." },
        { (ScenarioNarrative value) => value.SuccessfulOutcome, "What is true when the scenario succeeds, one statement per entry, at most 200 entries." },
        { (ScenarioNarrative value) => value.AlternativeOutcomes, "Named alternatives to the successful outcome, at most 200." },
        { (ScenarioNarrative value) => value.OpenQuestions, "Business questions not yet answered, at most 200." },
        { (ScenarioNarrative value) => value.SourceSections, "Where the scenario comes from, such as the sections of a source document. Empty for none." },
        { (ScenarioNarrative value) => value.Placement, "Where the scenario appears in the catalogue; null leaves it unfiled." },
        { (ScenarioNarrative value) => value.ProcessDiagram, "Mermaid flowchart source for the decision paths; null or empty for none." },

        { (SaveScenario value) => value.WorkspaceId, "ID of the workspace, from designer_workspace_list." },
        { (SaveScenario value) => value.DomainId, "ID of the context, from designer_domain_list." },
        { (SaveScenario value) => value.Id, $"Stable scenario ID chosen by the author, such as accept-order, at most {Scenario.MaximumIdLength} characters. An existing ID edits that scenario." },
        { (SaveScenario value) => value.Title, $"Title of the scenario, at most {Scenario.MaximumTitleLength} characters." },
        { (SaveScenario value) => value.Narrative, "The authored scenario content." },
        { (SaveScenario value) => value.ExpectedVersion, "Version of the scenario as last read from designer_scenario_list. Required when editing; omit when creating." },
        { (SaveScenario value) => value.NewProcessFlowId, "A new, unused flow ID (UUID) to create a root flow for a scenario that has none and attach it in the same save; omit to leave the flow unchanged." },

        { (ReorderScenarios value) => value.WorkspaceId, "ID of the workspace, from designer_workspace_list." },
        { (ReorderScenarios value) => value.DomainId, "ID of the context, from designer_domain_list." },
        { (ReorderScenarios value) => value.Section, "Title of the section to reorder; empty selects the unnamed section." },
        { (ReorderScenarios value) => value.Order, "Every current scenario of the section, once, in the new order. Scenarios of one group must stay next to each other." },

        { (ScenarioOrderItem value) => value.Id, "Scenario ID, from designer_scenario_list." },
        { (ScenarioOrderItem value) => value.ExpectedVersion, "Version of the scenario as last read from designer_scenario_list." },

        { (SetScenarioFlow value) => value.WorkspaceId, "ID of the workspace, from designer_workspace_list." },
        { (SetScenarioFlow value) => value.DomainId, "ID of the context, from designer_domain_list." },
        { (SetScenarioFlow value) => value.ScenarioId, "Scenario ID, from designer_scenario_list." },
        { (SetScenarioFlow value) => value.ProcessFlowId, "ID of a root flow of the same context, from designer_flow_list, or null to clear the scenario's flow. Always send the member." },
        { (SetScenarioFlow value) => value.ExpectedVersion, "Version of the scenario as last read from designer_scenario_list." },

        { (ScenarioDetail value) => value.WorkspaceId, "ID of the workspace that owns the scenario." },
        { (ScenarioDetail value) => value.DomainId, "ID of the context that owns the scenario." },
        { (ScenarioDetail value) => value.Id, "Stable scenario ID. Pass it as scenarioId to other Designer tools." },
        { (ScenarioDetail value) => value.Title, "Title of the scenario." },
        { (ScenarioDetail value) => value.Narrative, "The authored scenario content." },
        { (ScenarioDetail value) => value.ProcessFlowId, "ID of the scenario's root flow; null when it has none." },
        { (ScenarioDetail value) => value.Version, "Current version. Pass it as expectedVersion to edit, reorder or reassign the scenario." },

        { (SaveProcessFlow value) => value.WorkspaceId, "ID of the workspace, from designer_workspace_list." },
        { (SaveProcessFlow value) => value.DomainId, "ID of the context, from designer_domain_list." },
        { (SaveProcessFlow value) => value.Id, "Flow ID (UUID). An existing ID edits that flow; a new UUID creates one." },
        { (SaveProcessFlow value) => value.Name, "Name of the flow." },
        { (SaveProcessFlow value) => value.ParentFlowId, "ID of the parent flow, from designer_flow_list; null for a root flow." },
        { (SaveProcessFlow value) => value.Position, "Position among the parent's steps and child flows, from 0; null for a root flow. Positions under one parent are distinct." },
        { (SaveProcessFlow value) => value.ExpectedVersion, "Structure version of the flow as last read from designer_flow_read. Required when editing; omit when creating." },
        { (SaveProcessFlow value) => value.ExpectedParentVersion, "Structure version of the new parent flow. Required when the flow moves to it or changes position under it." },
        { (SaveProcessFlow value) => value.ExpectedPreviousParentVersion, "Structure version of the parent the flow leaves. Required when the flow moves away from a parent." },
        { (SaveProcessFlow value) => value.Steps, "Steps to create, edit or retire in this flow; steps not listed stay as they are. Null or empty changes no step." },
        { (SaveProcessFlow value) => value.ChildPositions, "New positions for direct child flows; children not listed keep theirs. Null or empty moves none." },

        { (ChildFlowPositionInput value) => value.Id, "ID of a direct child flow, from designer_flow_list." },
        { (ChildFlowPositionInput value) => value.Position, "New position among the parent's steps and child flows, from 0." },
        { (ChildFlowPositionInput value) => value.ExpectedVersion, "Structure version of the child flow as last read." },

        { (ProcessStepInput value) => value.Id, "Step ID (UUID). An existing ID edits that step; a new UUID creates one. A step cannot move to another flow." },
        { (ProcessStepInput value) => value.Label, "Short label of the step." },
        { (ProcessStepInput value) => value.Description, "What happens in the step. Requirements and evidence are reviewed against this wording." },
        { (ProcessStepInput value) => value.Position, "Position among the flow's steps and child flows, from 0. Active steps and child flows need distinct positions." },
        { (ProcessStepInput value) => value.Retire, "True retires the step: it leaves the flow but keeps its requirements and evidence history. Only an active step can be retired." },

        { (ProcessFlowDetail value) => value.Id, "Flow ID. Pass it as flowId or parentFlowId." },
        { (ProcessFlowDetail value) => value.Name, "Name of the flow." },
        { (ProcessFlowDetail value) => value.ParentFlowId, "ID of the parent flow; null for a root flow." },
        { (ProcessFlowDetail value) => value.Position, "Position under the parent; null for a root flow." },
        { (ProcessFlowDetail value) => value.StructureVersion, "Version of the flow's direct structure. Pass it as expectedVersion, expectedParentVersion or expectedPreviousParentVersion." },

        { (ProcessStepDetail value) => value.Id, "Step ID. Pass it as stepId to requirement and evidence tools." },
        { (ProcessStepDetail value) => value.ProcessFlowId, "ID of the flow that owns the step." },
        { (ProcessStepDetail value) => value.Label, "Short label of the step." },
        { (ProcessStepDetail value) => value.Description, "What happens in the step." },
        { (ProcessStepDetail value) => value.Position, "Position among the flow's steps and child flows." },
        { (ProcessStepDetail value) => value.RetiredAtUtc, "When the step was retired, in UTC; null for an active step." },
        { (ProcessStepDetail value) => value.DescriptionVersion, "Hash of the current step wording. Pass it as expectedStepVersion when recording implementation evidence." },

        { (ProcessFlowResult value) => value.Flow, "The flow and its structure version." },
        { (ProcessFlowResult value) => value.Steps, "The flow's own steps in position order, retired steps included." },
        { (ProcessFlowResult value) => value.DirectChildPositions, "Positions taken by the flow's direct child flows, which steps cannot use." }
    };
}
