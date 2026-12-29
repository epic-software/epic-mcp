using Epic.Designer.Addresses;
using Epic.Designer.Contracts;
using Epic.Requests;

namespace Epic.Designer.Requests;

/// <summary>
/// The request type <c>designer.unlink_requirement_work_item</c>: removes the link of a requirement to a work item.
/// </summary>
/// <remarks>
/// It carries no version, because a link has none: it states that the item is not linked. When it was not, nothing
/// changes and the receipt says so.
/// </remarks>
public sealed class UnlinkRequirementWorkItemRequest() : DesignerEvidenceRequestType<DesignerRequirementTarget, UnlinkWorkItemInput>(TypeName, "requirement")
{
    /// <summary>
    /// The name of the request type.
    /// </summary>
    public const string TypeName = DesignerRequestTypes.Module + ".unlink_requirement_work_item";

    /// <inheritdoc/>
    protected override DesignerRequirementTarget? ReadTarget(string address) => DesignerAddress.ReadRequirement(address);

    /// <inheritdoc/>
    protected override string AddressOf(DesignerRequirementTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return DesignerAddress.OfRequirement(target.WorkspaceId, LinkRequirementRequest.CanonicalId(target));
    }

    /// <inheritdoc/>
    protected override ValueTask<RequestResult> RunAsync(DesignerRequestOperations services,
        RequestCall<DesignerRequirementTarget, UnlinkWorkItemInput> request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(request);
        if (ReadId(request.Input.ReferenceId, "referenceId", out Guid? read) is { } refused)
        {
            return ValueTask.FromResult<RequestResult>(refused);
        }

        IDesignerWorkItemRecords workItems = Registered(services.WorkItems);
        Guid referenceId = read!.Value;
        DesignerRequirementTarget target = request.Target;
        return RecordAsync(services, request, target.WorkspaceId,
            token =>
            {
                ReasonOf(request.Input.Reason);
                return workItems.UnlinkRequirementAsync(target.WorkspaceId, target.RequirementId, referenceId, token);
            },
            unlinked => Unlinked(AddressOf(target), referenceId, unlinked, request.Input.Reason), cancellationToken);
    }
}
