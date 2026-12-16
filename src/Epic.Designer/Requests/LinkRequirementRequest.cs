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
/// A link has no address of its own. Its effect is <c>linked</c> at the address of the requirement, with the step ID as
/// its name and the wording version of the requirement as its revision; a link changes no version of the step or its
/// flow. When the request made the requirement, a <c>created</c> effect at the same address follows. The target is
/// written in upper case, as Designer keeps the ID, so <c>req-01</c> and <c>REQ-01</c> are one target.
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
        return DesignerAddress.OfRequirement(target.WorkspaceId, CanonicalId(target));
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
            async token =>
            {
                // The requirements are read in the same unit before the link, so the receipt can say whether the link made one.
                string id = CanonicalId(target);
                bool existed = (await services.Requirements.ListRequirementsAsync(target.WorkspaceId, token).ConfigureAwait(false))
                    .Any(requirement => requirement.Id == id);
                StepRequirementLinkReceipt linked = await services.Requirements.LinkRequirementAsync(link, token).ConfigureAwait(false);
                return (Linked: linked, Existed: existed);
            },
            made =>
            {
                RequirementDetail requirement = made.Linked.Requirement;
                string address = DesignerAddress.OfRequirement(target.WorkspaceId, requirement.Id);
                // The link comes first: it is what every send of this type makes.
                var linkEffect = new RequestEffect(DesignerEffects.Linked, address, Revision: requirement.DescriptionVersion)
                {
                    Name = made.Linked.StepId.ToString("D")
                };
                return made.Existed
                    ? new RequestMade([linkEffect], $"Requirement {requirement.Id} applies to step {made.Linked.StepId:D}.")
                    : new RequestMade([linkEffect, new RequestEffect(DesignerEffects.Created, address, Revision: requirement.DescriptionVersion)],
                        $"Requirement {requirement.Id} created and applies to step {made.Linked.StepId:D}.");
            },
            cancellationToken,
            new DesignerRefusalContext(false, new Dictionary<string, string> { ["requirement"] = AddressOf(target) },
                $"{RequestEnvelope.Names.Input}.stepId"));
    }

    /// <summary>
    /// Writes the requirement ID as Designer keeps it: upper case, so one requirement has one address whatever case a
    /// caller wrote.
    /// </summary>
    /// <param name="target">The target.</param>
    /// <returns>The ID in upper case.</returns>
    internal static string CanonicalId(DesignerRequirementTarget target) => target.RequirementId.ToUpperInvariant();
}
