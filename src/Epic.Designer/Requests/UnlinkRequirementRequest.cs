using Epic.Designer.Addresses;
using Epic.Designer.Domain;
using Epic.Requests;

namespace Epic.Designer.Requests;

/// <summary>
/// The request type <c>designer.unlink_requirement</c>: unlinks a shared requirement from one step while its
/// implementation history stays. Unlinking a link that is not active changes nothing.
/// </summary>
/// <remarks>
/// <para>
/// The target is the requirement and the input names the step, as for <c>designer.link_requirement</c>. Its effect is
/// <c>removed</c> at the address of the requirement, with the step ID as its name; the requirement stays.
/// </para>
/// <para>
/// A host that several people share does not offer it: a removal there waits for its own rules.
/// </para>
/// </remarks>
public sealed class UnlinkRequirementRequest() : DesignerRequestType<DesignerRequirementTarget, UnlinkRequirementInput>(TypeName, "requirement")
{
    /// <summary>
    /// The name of the request type.
    /// </summary>
    public const string TypeName = DesignerRequestTypes.Module + ".unlink_requirement";

    /// <inheritdoc/>
    private protected override bool OfferedOnSharedHost => false;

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
        RequestCall<DesignerRequirementTarget, UnlinkRequirementInput> request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(request);
        if (ReadId(request.Input.StepId ?? "", "stepId", out Guid? read) is { } refused)
        {
            return ValueTask.FromResult<RequestResult>(refused);
        }

        Guid stepId = read!.Value;
        DesignerRequirementTarget target = request.Target;
        return RecordAsync(services, request, target.WorkspaceId,
            async token =>
            {
                await services.Requirements.UnlinkRequirementAsync(target.WorkspaceId, stepId, target.RequirementId, token).ConfigureAwait(false);
                return true;
            },
            _ =>
            {
                // The service accepted the ID, so it is valid; the effect names the requirement as Designer keeps it.
                string id = Requirement.NormalizeId(target.RequirementId);
                var link = new RequestEffect(DesignerEffects.Removed, DesignerAddress.OfRequirement(target.WorkspaceId, id)) { Name = stepId.ToString("D") };
                return new RequestMade([link], Removal($"Requirement {id} unlinked from step {stepId:D}", request.Input.Reason));
            },
            cancellationToken);
    }
}
