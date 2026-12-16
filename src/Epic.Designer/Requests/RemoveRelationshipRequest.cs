using Epic.Designer.Addresses;
using Epic.Designer.Contracts;
using Epic.Requests;

namespace Epic.Designer.Requests;

/// <summary>
/// The request type <c>designer.remove_relationship</c>: removes the relationship at a role of a concept, at the
/// version that was read. Both concepts stay.
/// </summary>
/// <remarks>
/// <para>
/// The removal advances the version of the domain, so the receipt names the domain with its new version next to the
/// relationship that went.
/// </para>
/// <para>
/// A host that several people share does not offer it: a removal there waits for its own rules.
/// </para>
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
                // A removal advances the version of the domain, so that an old edit cannot reach a role made again later.
                // The domain is read before and after in the same unit.
                long before = (await services.Definitions.ReadDomainAsync(relationship.WorkspaceId, relationship.DomainId, token)
                    .ConfigureAwait(false)).Domain.Version;
                await services.Definitions.RemoveRelationshipAsync(relationship.WorkspaceId, relationship.DomainId, relationship.SourceId,
                    relationship.Role, version, token).ConfigureAwait(false);
                DomainDetail after = (await services.Definitions.ReadDomainAsync(relationship.WorkspaceId, relationship.DomainId, token)
                    .ConfigureAwait(false)).Domain;
                return (Before: before, After: after);
            },
            domain => new RequestMade(
            [
                Removed(AddressOf(relationship), version),
                Revised(DesignerAddress.OfDomain(relationship.WorkspaceId, domain.After.Id), domain.Before, domain.After.Version)
            ], Removal($"Relationship at the role {relationship.Role} removed", request.Input.Reason)),
            cancellationToken);
    }
}
