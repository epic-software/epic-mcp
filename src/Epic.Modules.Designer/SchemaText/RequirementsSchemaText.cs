using Epic.Designer.Contracts;
using Epic.Mcp;

namespace Epic.Modules.Designer.SchemaText;

/// <summary>
/// Holds what a model reads for the members of the records in <c>Epic.Designer.Contracts/Requirements.cs</c>.
/// </summary>
internal static class RequirementsSchemaText
{
    /// <summary>
    /// Gets the text per member.
    /// </summary>
    internal static SchemaDescriptions Descriptions { get; } = new()
    {
        { (LinkStepRequirement value) => value.WorkspaceId, "ID of the workspace, from designer_workspace_list." },
        { (LinkStepRequirement value) => value.StepId, "ID of an active step, from designer_flow_read or designer_scenario_trace." },
        { (LinkStepRequirement value) => value.RequirementId, "Requirement ID, such as REQ-01, at most 200 characters; letter case is ignored. An ID from designer_requirement_list reuses that requirement." },
        { (LinkStepRequirement value) => value.Description, "Wording of a new requirement. Required when the ID is new; for an existing ID omit it or repeat its exact wording." },

        { (EditRequirement value) => value.WorkspaceId, "ID of the workspace, from designer_workspace_list." },
        { (EditRequirement value) => value.RequirementId, "Requirement ID, from designer_requirement_list." },
        { (EditRequirement value) => value.Description, "The new wording. Every step that uses the requirement shares it." },
        { (EditRequirement value) => value.ExpectedVersion, "Wording version as last read, the descriptionVersion from designer_requirement_list." },

        { (RequirementDetail value) => value.Id, "Requirement ID, in upper case." },
        { (RequirementDetail value) => value.Description, "Current wording of the requirement." },
        { (RequirementDetail value) => value.DescriptionVersion, "Hash of the current wording. Pass it as expectedVersion or expectedRequirementVersion." },

        { (StepRequirementLinkReceipt value) => value.StepId, "ID of the linked step." },
        { (StepRequirementLinkReceipt value) => value.Requirement, "The requirement with its current wording." },

        { (StepRequirementDetail value) => value.StepId, "ID of the step." },
        { (StepRequirementDetail value) => value.Requirement, "The requirement with its current wording." },
        { (StepRequirementDetail value) => value.UnlinkedAtUtc, "When the requirement was unlinked from the step, in UTC; null while it is linked." },
        { (StepRequirementDetail value) => value.LatestUpdates, "The latest assessment per Git source and branch that the caller can currently read." },

        { (RequirementApplicability value) => value.DomainId, "ID of the context that owns the step." },
        { (RequirementApplicability value) => value.Step, "The step that uses the requirement." },
        { (RequirementApplicability value) => value.LatestUpdates, "The latest assessment per Git source and branch that the caller can currently read." }
    };
}
