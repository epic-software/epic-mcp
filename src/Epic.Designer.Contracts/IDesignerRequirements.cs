namespace Epic.Designer.Contracts;

/// <summary>
/// Defines the Designer operations for requirements.
/// </summary>
public interface IDesignerRequirements
{
    /// <summary>
    /// Lists shared requirements in the workspace.
    /// </summary>
    Task<RequirementDetail[]> ListRequirementsAsync(Guid workspaceId, CancellationToken cancellationToken);

    /// <summary>
    /// Creates or reactivates a step requirement.
    /// </summary>
    Task<StepRequirementLinkReceipt> LinkRequirementAsync(LinkStepRequirement request, CancellationToken cancellationToken);

    /// <summary>
    /// Hides a link from active views while retaining its history.
    /// </summary>
    /// <returns>True when the link was active and is unlinked now; false when there was no active link, and nothing changed.</returns>
    Task<bool> UnlinkRequirementAsync(Guid workspaceId, Guid stepId, string requirementId, CancellationToken cancellationToken);

    /// <summary>
    /// Edits the wording shared by all linked steps.
    /// </summary>
    Task<RequirementDetail> EditRequirementAsync(EditRequirement request, CancellationToken cancellationToken);
}
