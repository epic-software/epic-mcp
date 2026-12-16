using Epic.Designer.Contracts;
using Epic.Designer.Data.Remote.Hosting;

namespace Epic.Designer.Data.Remote.Services;

/// <summary>
/// The shared requirements of Designer on the host, read by route. A change is not offered: nothing is sent for it.
/// </summary>
/// <param name="host">The Designer API of the host.</param>
internal sealed class RemoteDesignerRequirements(DesignerHost host) : IDesignerRequirements
{
    /// <inheritdoc />
    public Task<RequirementDetail[]> ListRequirementsAsync(Guid workspaceId, CancellationToken cancellationToken) =>
        host.ReadAsync<RequirementDetail[]>(DesignerHostPaths.Requirements(workspaceId), cancellationToken);

    /// <inheritdoc />
    /// <remarks>Not offered. Nothing is sent.</remarks>
    public Task<StepRequirementLinkReceipt> LinkRequirementAsync(LinkStepRequirement request, CancellationToken cancellationToken) =>
        RemoteChanges.Refuse<StepRequirementLinkReceipt>();

    /// <inheritdoc />
    /// <remarks>Not offered. Nothing is sent.</remarks>
    public Task<bool> UnlinkRequirementAsync(Guid workspaceId, Guid stepId, string requirementId, CancellationToken cancellationToken) =>
        RemoteChanges.Refuse<bool>();

    /// <inheritdoc />
    /// <remarks>Not offered. Nothing is sent.</remarks>
    public Task<RequirementDetail> EditRequirementAsync(EditRequirement request, CancellationToken cancellationToken) =>
        RemoteChanges.Refuse<RequirementDetail>();
}
