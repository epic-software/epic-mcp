using Epic.Designer.Addresses;
using Epic.Requests;

namespace Epic.Designer.Requests;

/// <summary>
/// The request type <c>designer.remove_relationship</c>: removes the relationship at a role of a concept, at the
/// version that was read. Both concepts stay.
/// </summary>
/// <remarks>
/// A host that several people share does not offer it: a removal there waits for its own rules.
/// </remarks>
public sealed class RemoveRelationshipRequest() : DesignerRequestType<DesignerRelationshipTarget, RemoveRelationshipInput>(TypeName, "relationship")
{
    /// <summary>
    /// The name of the request type.
    /// </summary>
    public const string TypeName = DesignerRequestTypes.Module + ".remove_relationship";

    /// <inheritdoc/>
    public override IReadOnlyList<RequestPrecondition> Preconditions => RequiredVersion;

    /// <inheritdoc/>
    private protected override bool OfferedOnSharedHost => false;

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
        RequestCall<DesignerRelationshipTarget, RemoveRelationshipInput> request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(request);
        if (ReadVersion(request, edits: true, out long? read) is { } refused)
        {
            return ValueTask.FromResult<RequestResult>(refused);
        }

        long version = read!.Value;
        DesignerRelationshipTarget relationship = request.Target;
        return RecordAsync(services, request, relationship.WorkspaceId,
            async token =>
            {
                await services.Definitions.RemoveRelationshipAsync(relationship.WorkspaceId, relationship.DomainId, relationship.SourceId,
                    relationship.Role, version, token).ConfigureAwait(false);
                return true;
            },
            _ => new RequestMade([Removed(AddressOf(relationship), version)],
                Removal($"Relationship at the role {relationship.Role} removed", request.Input.Reason)),
            cancellationToken);
    }
}
