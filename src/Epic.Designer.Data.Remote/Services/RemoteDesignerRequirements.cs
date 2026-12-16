using Epic.Designer.Addresses;
using Epic.Designer.Contracts;
using Epic.Designer.Data.Remote.Hosting;
using Epic.Designer.Requests;

namespace Epic.Designer.Data.Remote.Services;

/// <summary>
/// The shared requirements of Designer on the host: the list by route, and an edit or a link as one typed request
/// whose result is read back. A shared host does not offer unlinking.
/// </summary>
/// <param name="host">The Designer API of the host.</param>
internal sealed class RemoteDesignerRequirements(DesignerHost host) : IDesignerRequirements
{
    /// <inheritdoc />
    public Task<RequirementDetail[]> ListRequirementsAsync(Guid workspaceId, CancellationToken cancellationToken) =>
        host.ReadAsync<RequirementDetail[]>(DesignerHostPaths.Requirements(workspaceId), cancellationToken);

    /// <inheritdoc />
    public async Task<StepRequirementLinkReceipt> LinkRequirementAsync(LinkStepRequirement request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        string target = DesignerHost.Address(() => DesignerAddress.OfRequirement(request.WorkspaceId, request.RequirementId));
        DesignerHostReceipt receipt = await host.SendAsync(LinkRequirementRequest.TypeName, target, null,
            new LinkRequirementInput(request.StepId.ToString("D"), request.Description), Guid.NewGuid(), cancellationToken).ConfigureAwait(false);

        // The effect names the requirement as the host keeps it, and the linked step by its ID.
        DesignerHostEffect link = receipt.Effects?.FirstOrDefault(effect => DesignerAddress.ReadRequirement(effect.Address) is not null)
            ?? throw DesignerHost.Unanswered(null);
        Guid stepId = Guid.TryParseExact(link.Name, "D", out Guid named) ? named : throw DesignerHost.Unanswered(null);
        RequirementDetail requirement = await RequirementAsync(DesignerAddress.ReadRequirement(link.Address)!, cancellationToken).ConfigureAwait(false);
        return new(stepId, requirement);
    }

    /// <inheritdoc />
    /// <remarks>A shared host does not offer it. Nothing is sent.</remarks>
    public Task UnlinkRequirementAsync(Guid workspaceId, Guid stepId, string requirementId, CancellationToken cancellationToken) =>
        Task.FromException(SharedHost.NotAvailable());

    /// <inheritdoc />
    public async Task<RequirementDetail> EditRequirementAsync(EditRequirement request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        string target = DesignerHost.Address(() => DesignerAddress.OfRequirement(request.WorkspaceId, request.RequirementId));
        DesignerHostReceipt receipt = await host.SendAsync(EditRequirementRequest.TypeName, target, request.ExpectedVersion,
            new EditRequirementInput(request.Description), Guid.NewGuid(), cancellationToken).ConfigureAwait(false);
        return await RequirementAsync(DesignerHost.Made(receipt, DesignerAddress.ReadRequirement), cancellationToken).ConfigureAwait(false);
    }

    private async Task<RequirementDetail> RequirementAsync(DesignerRequirementTarget saved, CancellationToken cancellationToken)
    {
        RequirementDetail[] requirements = await DesignerHost.ReadBackAsync(() => ListRequirementsAsync(saved.WorkspaceId, cancellationToken))
            .ConfigureAwait(false);
        return requirements.FirstOrDefault(requirement => requirement.Id == saved.RequirementId) ?? throw DesignerHost.Unanswered(null);
    }
}
