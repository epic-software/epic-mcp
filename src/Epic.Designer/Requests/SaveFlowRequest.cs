using Epic.Designer.Addresses;
using Epic.Designer.Contracts;
using Epic.Requests;

namespace Epic.Designer.Requests;

/// <summary>
/// The request type <c>designer.save_flow</c>: creates or edits one process flow, its place under a parent and the
/// steps and child positions it lists.
/// </summary>
/// <remarks>
/// The caller chooses the ID of a new flow, so its address exists before it does. Without <c>expectedVersion</c> the
/// request creates the flow; with it, it edits the flow at that structure version. The service tells the two apart
/// and refuses a flow that exists at another version. The versions of a parent and of child flows are part of the
/// input, because they are versions of other flows.
/// </remarks>
public sealed class SaveFlowRequest() : DesignerRequestType<DesignerFlowTarget, SaveFlowInput>(TypeName, "flow")
{
    /// <summary>
    /// The name of the request type.
    /// </summary>
    public const string TypeName = DesignerRequestTypes.Module + ".save_flow";

    /// <inheritdoc/>
    public override IReadOnlyList<RequestPrecondition> Preconditions => OptionalVersion;

    /// <inheritdoc/>
    protected override DesignerFlowTarget? ReadTarget(string address) => DesignerAddress.ReadFlow(address);

    /// <inheritdoc/>
    protected override string AddressOf(DesignerFlowTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return DesignerAddress.OfFlow(target.WorkspaceId, target.DomainId, target.FlowId);
    }

    /// <inheritdoc/>
    protected override ValueTask<RequestResult> RunAsync(DesignerRequestOperations services, RequestCall<DesignerFlowTarget, SaveFlowInput> request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(request);
        SaveFlowInput input = request.Input;
        RequestResult.Refused? refused = ReadVersion(request, edits: null, out long? version);
        Guid? parentId = null;
        ProcessStepInput[]? steps = null;
        ChildFlowPositionInput[]? children = null;
        if ((refused ??= ReadId(input.ParentFlowId, "parentFlowId", out parentId) ?? ReadSteps(input.Steps, out steps)
            ?? ReadChildren(input.ChildPositions, out children)) is { } refusal)
        {
            return ValueTask.FromResult<RequestResult>(refusal);
        }

        DesignerFlowTarget target = request.Target;
        var save = new SaveProcessFlow(target.WorkspaceId, target.DomainId, target.FlowId, input.Name, parentId, input.Position, version,
            input.ExpectedParentVersion, input.ExpectedPreviousParentVersion, steps, children);
        return RecordAsync(services, request, target.WorkspaceId,
            async token =>
            {
                // A save also advances the parent it joins, the parent it leaves and each child it moves. The flows of the
                // domain are read before and after in the same unit, and every flow whose version changed is named.
                ProcessFlowDetail[] before = await services.Processes.ListFlowsAsync(target.WorkspaceId, target.DomainId, token).ConfigureAwait(false);
                ProcessFlowResult saved = await services.Processes.SaveFlowAsync(save, token).ConfigureAwait(false);
                ProcessFlowDetail[] after = await services.Processes.ListFlowsAsync(target.WorkspaceId, target.DomainId, token).ConfigureAwait(false);
                return (Saved: saved, Before: before, After: after);
            },
            made =>
            {
                ProcessFlowDetail flow = made.Saved.Flow;
                RequestEffect own = version is null
                    ? Created(DesignerAddress.OfFlow(target.WorkspaceId, target.DomainId, flow.Id), flow.StructureVersion)
                    : Revised(DesignerAddress.OfFlow(target.WorkspaceId, target.DomainId, flow.Id), version, flow.StructureVersion);
                Dictionary<Guid, long> previous = made.Before.ToDictionary(item => item.Id, item => item.StructureVersion);
                RequestEffect[] related =
                [
                    .. made.After.Where(item => item.Id != flow.Id && previous.TryGetValue(item.Id, out long read) && read != item.StructureVersion)
                        .OrderBy(item => item.Id)
                        .Select(item => Revised(DesignerAddress.OfFlow(target.WorkspaceId, target.DomainId, item.Id), previous[item.Id], item.StructureVersion))
                ];
                return new RequestMade([own, .. related], version is null ? $"Flow {flow.Name} created." : $"Flow {flow.Name} changed.");
            },
            cancellationToken, new DesignerRefusalContext(false, StepField: $"{RequestEnvelope.Names.Input}.steps"));
    }

    private static RequestResult.Refused? ReadSteps(FlowStepInput[]? input, out ProcessStepInput[]? steps)
    {
        steps = null;
        if (input is null)
        {
            return null;
        }

        var read = new ProcessStepInput[input.Length];
        for (int index = 0; index < input.Length; index++)
        {
            FlowStepInput step = input[index];
            if (ReadId(step.Id, $"steps[{index}].id", out Guid? id) is { } refused)
            {
                return refused;
            }

            read[index] = new ProcessStepInput(id!.Value, step.Label, step.Description, step.Position, step.Retire);
        }

        steps = read;
        return null;
    }

    private static RequestResult.Refused? ReadChildren(FlowChildPositionInput[]? input, out ChildFlowPositionInput[]? children)
    {
        children = null;
        if (input is null)
        {
            return null;
        }

        var read = new ChildFlowPositionInput[input.Length];
        for (int index = 0; index < input.Length; index++)
        {
            FlowChildPositionInput child = input[index];
            if (ReadId(child.Id, $"childPositions[{index}].id", out Guid? id) is { } refused)
            {
                return refused;
            }

            read[index] = new ChildFlowPositionInput(id!.Value, child.Position, child.ExpectedVersion);
        }

        children = read;
        return null;
    }
}
