using Epic.Designer.Addresses;
using Epic.Designer.Contracts;
using Epic.Requests;

namespace Epic.Designer.Requests;

/// <summary>
/// The request type <c>designer.unlink_scenario_work_item</c>: removes the link of a scenario to a work item.
/// </summary>
/// <remarks>
/// It carries no version, because a link has none: it states that the item is not linked. When it was not, nothing
/// changes and the receipt says so.
/// </remarks>
public sealed class UnlinkScenarioWorkItemRequest() : DesignerEvidenceRequestType<DesignerScenarioTarget, UnlinkWorkItemInput>(TypeName, "scenario")
{
    /// <summary>
    /// The name of the request type.
    /// </summary>
    public const string TypeName = DesignerRequestTypes.Module + ".unlink_scenario_work_item";

    /// <inheritdoc/>
    protected override DesignerScenarioTarget? ReadTarget(string address) => DesignerAddress.ReadScenario(address);

    /// <inheritdoc/>
    protected override string AddressOf(DesignerScenarioTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return DesignerAddress.OfScenario(target.WorkspaceId, target.DomainId, target.ScenarioId);
    }

    /// <inheritdoc/>
    protected override ValueTask<RequestResult> RunAsync(DesignerRequestOperations services,
        RequestCall<DesignerScenarioTarget, UnlinkWorkItemInput> request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(request);
        if (ReadId(request.Input.ReferenceId, "referenceId", out Guid? read) is { } refused)
        {
            return ValueTask.FromResult<RequestResult>(refused);
        }

        IDesignerWorkItemRecords workItems = Registered(services.WorkItems);
        Guid referenceId = read!.Value;
        DesignerScenarioTarget target = request.Target;
        return RecordAsync(services, request, target.WorkspaceId,
            token =>
            {
                ReasonOf(request.Input.Reason);
                return workItems.UnlinkScenarioAsync(target.WorkspaceId, target.DomainId, target.ScenarioId, referenceId, token);
            },
            unlinked => Unlinked(AddressOf(target), referenceId, unlinked, request.Input.Reason), cancellationToken);
    }
}
