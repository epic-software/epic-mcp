using Epic.Designer.Addresses;
using Epic.Designer.Contracts;
using Epic.Requests;

namespace Epic.Designer.Requests;

/// <summary>
/// The request type <c>designer.edit_requirement</c>: changes the wording of a shared requirement at the wording
/// version that was read.
/// </summary>
/// <remarks>
/// The version of a requirement is a hash of its wording, not a number, so the handler passes it to the service as
/// the text it is, and the effect carries the hash before and after.
/// </remarks>
public sealed class EditRequirementRequest() : DesignerRequestType<DesignerRequirementTarget, EditRequirementInput>(TypeName, "requirement")
{
    /// <summary>
    /// The name of the request type.
    /// </summary>
    public const string TypeName = DesignerRequestTypes.Module + ".edit_requirement";

    /// <inheritdoc/>
    public override IReadOnlyList<RequestPrecondition> Preconditions => RequiredVersion;

    /// <inheritdoc/>
    protected override DesignerRequirementTarget? ReadTarget(string address) => DesignerAddress.ReadRequirement(address);

    /// <inheritdoc/>
    protected override string AddressOf(DesignerRequirementTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        // Designer keeps a requirement ID in upper case, so one requirement has one target whatever case a caller wrote.
        return DesignerAddress.OfRequirement(target.WorkspaceId, LinkRequirementRequest.CanonicalId(target));
    }

    /// <inheritdoc/>
    protected override ValueTask<RequestResult> RunAsync(DesignerRequestOperations services,
        RequestCall<DesignerRequirementTarget, EditRequirementInput> request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(request);
        if (ReadVersionText(request, out string version) is { } refused)
        {
            return ValueTask.FromResult<RequestResult>(refused);
        }

        DesignerRequirementTarget target = request.Target;
        var edit = new EditRequirement(target.WorkspaceId, target.RequirementId, request.Input.Description, version);
        return RecordAsync(services, request, target.WorkspaceId,
            token => services.Requirements.EditRequirementAsync(edit, token),
            saved => new RequestMade([Revised(DesignerAddress.OfRequirement(target.WorkspaceId, saved.Id), version, saved.DescriptionVersion)],
                $"Requirement {saved.Id} reworded."),
            cancellationToken);
    }
}
