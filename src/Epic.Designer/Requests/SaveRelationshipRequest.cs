using Epic.Designer.Addresses;
using Epic.Requests;

namespace Epic.Designer.Requests;

/// <summary>
/// The request type <c>designer.save_relationship</c>: saves the relationship at a role of a concept.
/// </summary>
/// <remarks>
/// The concept and the role name the relationship, so its address exists before it does. Without
/// <c>expectedVersion</c> the request takes a free role; with it, it replaces the relationship at that version. The
/// service tells the two apart and refuses a role that is held at another version.
/// </remarks>
public sealed class SaveRelationshipRequest() : DesignerRequestType<DesignerRelationshipTarget, SaveRelationshipInput>(TypeName, "relationship")
{
    /// <summary>
    /// The name of the request type.
    /// </summary>
    public const string TypeName = DesignerRequestTypes.Module + ".save_relationship";

    /// <inheritdoc/>
    public override IReadOnlyList<RequestPrecondition> Preconditions => OptionalVersion;

    /// <inheritdoc/>
    protected override DesignerRelationshipTarget? ReadTarget(string address) => DesignerAddress.ReadRelationship(address);

    /// <inheritdoc/>
    protected override string AddressOf(DesignerRelationshipTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return DesignerAddress.OfRelationship(target.WorkspaceId, target.DomainId, target.SourceId, target.Role);
    }

    /// <inheritdoc/>
    protected override ValueTask<RequestResult> RunAsync(DesignerRequestOperations services,
        RequestCall<DesignerRelationshipTarget, SaveRelationshipInput> request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(request);
        if (ReadVersion(request, edits: null, out long? version) is { } refused)
        {
            return ValueTask.FromResult<RequestResult>(refused);
        }

        DesignerRelationshipTarget relationship = request.Target;
        SaveRelationshipInput input = request.Input;
        return RecordAsync(services, request, relationship.WorkspaceId,
            token => services.Definitions.SaveRelationshipAsync(relationship.WorkspaceId, relationship.DomainId, relationship.SourceId,
                relationship.Role, input.TargetId, input.Kind, version, token),
            saved =>
            {
                string address = DesignerAddress.OfRelationship(relationship.WorkspaceId, saved.DomainId, saved.SourceId, saved.Role);
                string difference = $"{saved.Kind} relationship at the role {saved.Role} saved.";
                return version is null
                    ? new RequestMade([Created(address, saved.Version)], difference)
                    : new RequestMade([Revised(address, version, saved.Version)], difference);
            },
            cancellationToken);
    }
}
