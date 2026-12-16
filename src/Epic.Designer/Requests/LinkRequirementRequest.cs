using Epic.Designer.Addresses;
using Epic.Designer.Contracts;
using Epic.Requests;

namespace Epic.Designer.Requests;

/// <summary>
/// The request type <c>designer.link_requirement</c>: applies a shared requirement to one active step, or reactivates
/// an earlier link. A new requirement ID with a description creates the requirement in the same commit.
/// </summary>
/// <remarks>
/// <para>
/// The target is the requirement and the input names the step. The service finds a step by its ID in the workspace
/// alone; an address of a step would also name its domain and flow, which nothing checks. The author chooses the ID of
/// a requirement, so its address exists before it does, as the address of a scenario does.
/// </para>
/// <para>
/// A link has no address of its own. Its effect is <c>created</c> at the address of the requirement, with the step ID
/// as its name. The service does not say whether the requirement itself was new, so the effect names the link only.
/// </para>
/// </remarks>
public sealed class LinkRequirementRequest() : DesignerRequestType<DesignerRequirementTarget, LinkRequirementInput>(TypeName, "requirement")
{
    /// <summary>
    /// The name of the request type.
    /// </summary>
    public const string TypeName = DesignerRequestTypes.Module + ".link_requirement";

    /// <inheritdoc/>
    protected override DesignerRequirementTarget? ReadTarget(string address) => DesignerAddress.ReadRequirement(address);

    /// <inheritdoc/>
    protected override string AddressOf(DesignerRequirementTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return DesignerAddress.OfRequirement(target.WorkspaceId, target.RequirementId);
    }

    /// <inheritdoc/>
    protected override ValueTask<RequestResult> RunAsync(DesignerRequestOperations services,
        RequestCall<DesignerRequirementTarget, LinkRequirementInput> request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(request);
        if (ReadId(request.Input.StepId ?? "", "stepId", out Guid? stepId) is { } refused)
        {
            return ValueTask.FromResult<RequestResult>(refused);
        }

        DesignerRequirementTarget target = request.Target;
        var link = new LinkStepRequirement(target.WorkspaceId, stepId!.Value, target.RequirementId, request.Input.Description);
        return RecordAsync(services, request, target.WorkspaceId,
            token => services.Requirements.LinkRequirementAsync(link, token),
            linked => new RequestMade(
                [Created(DesignerAddress.OfRequirement(target.WorkspaceId, linked.Requirement.Id)) with { Name = linked.StepId.ToString("D") }],
                $"Requirement {linked.Requirement.Id} applies to step {linked.StepId:D}."),
            cancellationToken);
    }
}
