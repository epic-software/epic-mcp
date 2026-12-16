using Epic.Designer.Addresses;
using Epic.Designer.Contracts;
using Epic.Requests;

namespace Epic.Designer.Requests;

/// <summary>
/// The request type <c>designer.save_concept</c>: creates a concept in a domain, or edits a concept at the version
/// that was read.
/// </summary>
/// <remarks>
/// The address of a domain creates a concept, which gets its ID from the service; the address of a concept edits it
/// and needs <c>expectedVersion</c>. The service compares that version and refuses a stale edit.
/// </remarks>
public sealed class SaveConceptRequest()
    : DesignerRequestType<DesignerSaveTarget<DesignerDomainTarget, DesignerConceptTarget>, SaveConceptInput>(TypeName, "domain or concept")
{
    /// <summary>
    /// The name of the request type.
    /// </summary>
    public const string TypeName = DesignerRequestTypes.Module + ".save_concept";

    /// <inheritdoc/>
    public override IReadOnlyList<RequestPrecondition> Preconditions => OptionalVersion;

    /// <inheritdoc/>
    protected override DesignerSaveTarget<DesignerDomainTarget, DesignerConceptTarget>? ReadTarget(string address) =>
        DesignerSaveTarget<DesignerDomainTarget, DesignerConceptTarget>.Read(address, DesignerAddress.ReadDomain, DesignerAddress.ReadConcept);

    /// <inheritdoc/>
    protected override string AddressOf(DesignerSaveTarget<DesignerDomainTarget, DesignerConceptTarget> target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return target.Item is { } concept
            ? DesignerAddress.OfConcept(concept.WorkspaceId, concept.DomainId, concept.ConceptId)
            : DesignerAddress.OfDomain(target.Scope!.WorkspaceId, target.Scope.DomainId);
    }

    /// <inheritdoc/>
    protected override ValueTask<RequestResult> RunAsync(DesignerRequestOperations services,
        RequestCall<DesignerSaveTarget<DesignerDomainTarget, DesignerConceptTarget>, SaveConceptInput> request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(request);
        if (ReadVersion(request, request.Target.Edits, out long? version) is { } refused)
        {
            return ValueTask.FromResult<RequestResult>(refused);
        }

        DesignerConceptTarget? edited = request.Target.Item;
        Guid workspaceId = edited?.WorkspaceId ?? request.Target.Scope!.WorkspaceId;
        string domainId = edited?.DomainId ?? request.Target.Scope!.DomainId;
        SaveConceptInput input = request.Input;
        var concept = new ConceptInput(input.Name, input.Definition, input.Kind, input.Notes, input.ReviewStatus, version);
        return RecordAsync(services, request, workspaceId,
            token => services.Definitions.SaveConceptAsync(workspaceId, domainId, edited?.ConceptId, concept, token),
            saved =>
            {
                string address = DesignerAddress.OfConcept(workspaceId, saved.DomainId, saved.Id);
                return edited is null
                    ? new RequestMade([Created(address, saved.Version)], $"Concept {saved.Name} created.")
                    : new RequestMade([Revised(address, version, saved.Version)], $"Concept {saved.Name} changed.");
            },
            cancellationToken);
    }
}
