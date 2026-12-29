using Epic.Designer.Addresses;
using Epic.Designer.Contracts;
using Epic.Requests;

namespace Epic.Designer.Requests;

/// <summary>
/// The request type <c>designer.link_requirement_work_item</c>: links a work item to a requirement, as a PC resolved it at the
/// provider.
/// </summary>
/// <remarks>
/// It carries no version, because a link has none: linking the same item again keeps one link and gives it its latest
/// title. The effect names the requirement, with the reference ID that unlinks the item as its name.
/// </remarks>
public sealed class LinkRequirementWorkItemRequest() : DesignerEvidenceRequestType<DesignerRequirementTarget, WorkItemInput>(TypeName, "requirement")
{
    /// <summary>
    /// The name of the request type.
    /// </summary>
    public const string TypeName = DesignerRequestTypes.Module + ".link_requirement_work_item";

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
        RequestCall<DesignerRequirementTarget, WorkItemInput> request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(request);
        string author = "";
        if ((ReadItem(request.Input, out ResolvedWorkItem item) ?? ReadAuthor(services, request, out author)) is { } refused)
        {
            return ValueTask.FromResult<RequestResult>(refused);
        }

        IDesignerWorkItemRecords workItems = Registered(services.WorkItems);
        DesignerRequirementTarget target = request.Target;
        return RecordAsync(services, request, target.WorkspaceId,
            token => workItems.LinkRequirementAsync(target.WorkspaceId, target.RequirementId, item, author, token),
            linked => Linked(AddressOf(target), linked, request.Input), cancellationToken);
    }
}
