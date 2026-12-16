using Epic.Designer.Addresses;
using Epic.Designer.Contracts;
using Epic.Requests;

namespace Epic.Designer.Requests;

/// <summary>
/// The request type <c>designer.create_member</c>: creates a concept and the Contains relationship from the concept
/// it targets to the new one, in one commit.
/// </summary>
/// <remarks>
/// The target is the containing concept. The request creates two things, so it carries no version.
/// </remarks>
public sealed class CreateMemberRequest() : DesignerRequestType<DesignerConceptTarget, CreateMemberInput>(TypeName, "concept")
{
    /// <summary>
    /// The name of the request type.
    /// </summary>
    public const string TypeName = DesignerRequestTypes.Module + ".create_member";

    /// <inheritdoc/>
    protected override DesignerConceptTarget? ReadTarget(string address) => DesignerAddress.ReadConcept(address);

    /// <inheritdoc/>
    protected override string AddressOf(DesignerConceptTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return DesignerAddress.OfConcept(target.WorkspaceId, target.DomainId, target.ConceptId);
    }

    /// <inheritdoc/>
    protected override ValueTask<RequestResult> RunAsync(DesignerRequestOperations services, RequestCall<DesignerConceptTarget, CreateMemberInput> request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(request);
        DesignerConceptTarget source = request.Target;
        CreateMemberInput input = request.Input;
        var concept = new ConceptInput(input.Concept.Name, input.Concept.Definition, input.Concept.Kind, input.Concept.Notes,
            input.Concept.ReviewStatus);
        return RecordAsync(services, request, source.WorkspaceId,
            async token =>
            {
                ConceptDetail created = await services.Definitions.CreateMemberAsync(source.WorkspaceId, source.DomainId, source.ConceptId, input.Role,
                    concept, token).ConfigureAwait(false);
                // The domain keeps the role trimmed, and the service admitted it, so the trimmed role is not blank. The
                // relationship is read in the same unit, so its version is the one that the creation stored.
                string role = input.Role.Trim();
                DomainModel model = await services.Definitions.ReadDomainAsync(source.WorkspaceId, source.DomainId, token).ConfigureAwait(false);
                RelationshipDetail relationship = model.Relationships.Single(item => item.SourceId == source.ConceptId && item.Role == role);
                return (Concept: created, Relationship: relationship);
            },
            made => new RequestMade(
            [
                Created(DesignerAddress.OfConcept(source.WorkspaceId, made.Concept.DomainId, made.Concept.Id), made.Concept.Version),
                Created(DesignerAddress.OfRelationship(source.WorkspaceId, source.DomainId, source.ConceptId, made.Relationship.Role),
                    made.Relationship.Version)
            ], $"Concept {made.Concept.Name} created and contained at the role {made.Relationship.Role}."),
            cancellationToken);
    }
}
