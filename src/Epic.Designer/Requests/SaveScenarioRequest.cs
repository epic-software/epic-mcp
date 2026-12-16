using Epic.Designer.Addresses;
using Epic.Designer.Contracts;
using Epic.Requests;

namespace Epic.Designer.Requests;

/// <summary>
/// The request type <c>designer.save_scenario</c>: saves the title and narrative of a catalogue scenario.
/// </summary>
/// <remarks>
/// The author chooses the ID of a scenario, so its address exists before it does. Without <c>expectedVersion</c>
/// the request creates the scenario; with it, it edits the scenario at that version. The service tells the two apart
/// and refuses a scenario that exists at another version. A new flow ID also creates an empty root flow and attaches
/// it in the same commit.
/// </remarks>
public sealed class SaveScenarioRequest() : DesignerRequestType<DesignerScenarioTarget, SaveScenarioInput>(TypeName, "scenario")
{
    /// <summary>
    /// The name of the request type.
    /// </summary>
    public const string TypeName = DesignerRequestTypes.Module + ".save_scenario";

    /// <inheritdoc/>
    public override IReadOnlyList<RequestPrecondition> Preconditions => OptionalVersion;

    /// <inheritdoc/>
    protected override DesignerScenarioTarget? ReadTarget(string address) => DesignerAddress.ReadScenario(address);

    /// <inheritdoc/>
    protected override string AddressOf(DesignerScenarioTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return DesignerAddress.OfScenario(target.WorkspaceId, target.DomainId, target.ScenarioId);
    }

    /// <inheritdoc/>
    protected override ValueTask<RequestResult> RunAsync(DesignerRequestOperations services, RequestCall<DesignerScenarioTarget, SaveScenarioInput> request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(request);
        RequestResult.Refused? refused = ReadVersion(request, edits: null, out long? version);
        Guid? flowId = null;
        if ((refused ??= ReadId(request.Input.NewProcessFlowId, "newProcessFlowId", out flowId)) is { } refusal)
        {
            return ValueTask.FromResult<RequestResult>(refusal);
        }

        DesignerScenarioTarget target = request.Target;
        var save = new SaveScenario(target.WorkspaceId, target.DomainId, target.ScenarioId, request.Input.Title, request.Input.Narrative, version, flowId);
        return RecordAsync(services, request, target.WorkspaceId,
            async token =>
            {
                ScenarioDetail saved = await services.Processes.SaveScenarioAsync(save, token).ConfigureAwait(false);
                // The new root flow is read in the same unit, so its version is the one that the save stored.
                ProcessFlowDetail? root = flowId is { } newFlow
                    ? (await services.Processes.ReadFlowAsync(target.WorkspaceId, saved.DomainId, newFlow, token).ConfigureAwait(false)).Flow
                    : null;
                return (Scenario: saved, Root: root);
            },
            made =>
            {
                ScenarioDetail saved = made.Scenario;
                string address = DesignerAddress.OfScenario(target.WorkspaceId, saved.DomainId, saved.Id);
                RequestEffect scenario = version is null ? Created(address, saved.Version) : Revised(address, version, saved.Version);
                return made.Root is { } root
                    ? new RequestMade([scenario, Created(DesignerAddress.OfFlow(target.WorkspaceId, saved.DomainId, root.Id), root.StructureVersion)],
                        $"Scenario {saved.Title} saved with a new root flow.")
                    : new RequestMade([scenario], $"Scenario {saved.Title} saved.");
            },
            cancellationToken,
            new DesignerRefusalContext(false, Current: new Dictionary<string, string> { ["scenario"] = AddressOf(target) }));
    }
}
