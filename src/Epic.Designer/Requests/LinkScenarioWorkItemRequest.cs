using Epic.Designer.Addresses;
using Epic.Designer.Contracts;
using Epic.Requests;

namespace Epic.Designer.Requests;

/// <summary>
/// The request type <c>designer.link_scenario_work_item</c>: links a work item to a scenario, as a PC resolved it at the
/// provider.
/// </summary>
/// <remarks>
/// It carries no version, because a link has none: linking the same item again keeps one link and gives it its latest
/// title. The effect names the scenario, with the reference ID that unlinks the item as its name.
/// </remarks>
public sealed class LinkScenarioWorkItemRequest() : DesignerEvidenceRequestType<DesignerScenarioTarget, WorkItemInput>(TypeName, "scenario")
{
    /// <summary>
    /// The name of the request type.
    /// </summary>
    public const string TypeName = DesignerRequestTypes.Module + ".link_scenario_work_item";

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
        RequestCall<DesignerScenarioTarget, WorkItemInput> request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(request);
        string author = "";
        if ((ReadItem(request.Input, out ResolvedWorkItem item) ?? ReadAuthor(services, request, out author)) is { } refused)
        {
            return ValueTask.FromResult<RequestResult>(refused);
        }

        IDesignerWorkItemRecords workItems = Registered(services.WorkItems);
        DesignerScenarioTarget target = request.Target;
        return RecordAsync(services, request, target.WorkspaceId,
            token => workItems.LinkScenarioAsync(target.WorkspaceId, target.DomainId, target.ScenarioId, item, author, token),
            linked => Linked(AddressOf(target), linked, request.Input), cancellationToken);
    }
}
