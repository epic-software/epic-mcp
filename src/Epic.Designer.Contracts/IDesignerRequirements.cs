namespace Epic.Designer.Contracts;

/// <summary>
/// Defines the Designer operations for requirements.
/// </summary>
public interface IDesignerRequirements
{
    /// <summary>
    /// Lists shared requirements in the workspace.
    /// </summary>
    RequirementDetail[] ListRequirements(Guid workspaceId, CancellationToken cancellationToken);

    /// <summary>
    /// Creates or reactivates a step requirement.
    /// </summary>
    StepRequirementLinkReceipt LinkRequirement(LinkStepRequirement request, CancellationToken cancellationToken);

    /// <summary>
    /// Hides a link from active views while retaining its history.
    /// </summary>
    void UnlinkRequirement(Guid workspaceId, Guid stepId, string requirementId, CancellationToken cancellationToken);

    /// <summary>
    /// Edits the wording shared by all linked steps.
    /// </summary>
    RequirementDetail EditRequirement(EditRequirement request, CancellationToken cancellationToken);
}
