using Epic.Designer.Addresses;
using Epic.Designer.Contracts;
using Epic.Requests;

namespace Epic.Designer.Requests;

/// <summary>
/// The request type <c>designer.unlink_requirement</c>: unlinks a shared requirement from one step while its
/// implementation history stays. Unlinking a link that is not active changes nothing.
/// </summary>
/// <remarks>
/// <para>
/// The target is the requirement and the input names the step, as for <c>designer.link_requirement</c>. When a link
/// was active, its effect is <c>unlinked</c> at the address of the requirement, with the step ID as its name and the
/// wording version of the requirement as its revision, the counterpart of the effect of a link; the requirement stays.
/// When no link was active the request changed nothing, and its receipt names no effect.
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
        return DesignerAddress.OfRequirement(target.WorkspaceId, LinkRequirementRequest.CanonicalId(target));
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
        string id = LinkRequirementRequest.CanonicalId(target);
        return RecordAsync(services, request, target.WorkspaceId,
            async token =>
            {
                bool unlinked = await services.Requirements.UnlinkRequirementAsync(target.WorkspaceId, stepId, target.RequirementId, token)
                    .ConfigureAwait(false);
                // The wording version is read in the same unit, so a follow-up request can edit or link the requirement again.
                RequirementDetail? requirement = unlinked
                    ? (await services.Requirements.ListRequirementsAsync(target.WorkspaceId, token).ConfigureAwait(false))
                        .FirstOrDefault(item => item.Id == id)
                    : null;
                return (Unlinked: unlinked, Requirement: requirement);
            },
            made => made.Unlinked
                ? new RequestMade(
                    [
                        new RequestEffect(DesignerEffects.Unlinked, AddressOf(target), Revision: made.Requirement?.DescriptionVersion)
                        {
                            Name = stepId.ToString("D")
                        }
                    ], Removal($"Requirement {id} unlinked from step {stepId:D}", request.Input.Reason))
                : new RequestMade([], $"Nothing changed: requirement {id} was not linked to step {stepId:D}."),
            cancellationToken);
    }
}
