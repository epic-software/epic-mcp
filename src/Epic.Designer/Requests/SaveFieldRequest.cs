using Epic.Designer.Addresses;
using Epic.Designer.Contracts;
using Epic.Requests;

namespace Epic.Designer.Requests;

/// <summary>
/// The request type <c>designer.save_field</c>: creates a field of a concept, or edits a field at the version that
/// was read.
/// </summary>
/// <remarks>
/// The address of a concept creates a field, which gets its ID from the service; the address of a field edits it and
/// needs <c>expectedVersion</c>. The service compares that version and refuses a stale edit.
/// </remarks>
public sealed class SaveFieldRequest()
    : DesignerRequestType<DesignerSaveTarget<DesignerConceptTarget, DesignerFieldTarget>, SaveFieldInput>(TypeName, "concept or field")
{
    /// <summary>
    /// The name of the request type.
    /// </summary>
    public const string TypeName = DesignerRequestTypes.Module + ".save_field";

    /// <inheritdoc/>
    public override IReadOnlyList<RequestPrecondition> Preconditions => OptionalVersion;

    /// <inheritdoc/>
    protected override DesignerSaveTarget<DesignerConceptTarget, DesignerFieldTarget>? ReadTarget(string address) =>
        DesignerSaveTarget<DesignerConceptTarget, DesignerFieldTarget>.Read(address, DesignerAddress.ReadConcept, DesignerAddress.ReadField);

    /// <inheritdoc/>
    protected override string AddressOf(DesignerSaveTarget<DesignerConceptTarget, DesignerFieldTarget> target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return target.Item is { } field
            ? DesignerAddress.OfField(field.WorkspaceId, field.DomainId, field.ConceptId, field.FieldId)
            : DesignerAddress.OfConcept(target.Scope!.WorkspaceId, target.Scope.DomainId, target.Scope.ConceptId);
    }

    /// <inheritdoc/>
    protected override ValueTask<RequestResult> RunAsync(DesignerRequestOperations services,
        RequestCall<DesignerSaveTarget<DesignerConceptTarget, DesignerFieldTarget>, SaveFieldInput> request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(request);
        if (ReadVersion(request, request.Target.Edits, out long? version) is { } refused)
        {
            return ValueTask.FromResult<RequestResult>(refused);
        }

        DesignerFieldTarget? edited = request.Target.Item;
        DesignerConceptTarget? owner = request.Target.Scope;
        Guid workspaceId = edited?.WorkspaceId ?? owner!.WorkspaceId;
        string domainId = edited?.DomainId ?? owner!.DomainId;
        string conceptId = edited?.ConceptId ?? owner!.ConceptId;
        SaveFieldInput input = request.Input;
        var field = new FieldInput(input.Name, input.DataType, input.Required, input.Notes, version);
        return RecordAsync(services, request, workspaceId,
            token => services.Definitions.SaveFieldAsync(workspaceId, domainId, conceptId, edited?.FieldId, field, token),
            saved =>
            {
                string address = DesignerAddress.OfField(workspaceId, saved.DomainId, saved.ConceptId, saved.Id);
                return edited is null
                    ? new RequestMade([Created(address, saved.Version)], $"Field {saved.Name} created.")
                    : new RequestMade([Revised(address, version, saved.Version)], $"Field {saved.Name} changed.");
            },
            cancellationToken);
    }
}
