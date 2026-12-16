using Epic.Designer.Addresses;
using Epic.Requests;

namespace Epic.Designer.Requests;

/// <summary>
/// The request type <c>designer.remove_field</c>: removes a field at the version that was read.
/// </summary>
/// <remarks>
/// A host that several people share does not offer it: a removal there waits for its own rules.
/// </remarks>
public sealed class RemoveFieldRequest() : DesignerRequestType<DesignerFieldTarget, RemoveFieldInput>(TypeName, "field")
{
    /// <summary>
    /// The name of the request type.
    /// </summary>
    public const string TypeName = DesignerRequestTypes.Module + ".remove_field";

    /// <inheritdoc/>
    public override IReadOnlyList<RequestPrecondition> Preconditions => RequiredVersion;

    /// <inheritdoc/>
    private protected override bool OfferedOnSharedHost => false;

    /// <inheritdoc/>
    protected override DesignerFieldTarget? ReadTarget(string address) => DesignerAddress.ReadField(address);

    /// <inheritdoc/>
    protected override string AddressOf(DesignerFieldTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return DesignerAddress.OfField(target.WorkspaceId, target.DomainId, target.ConceptId, target.FieldId);
    }

    /// <inheritdoc/>
    protected override ValueTask<RequestResult> RunAsync(DesignerRequestOperations services, RequestCall<DesignerFieldTarget, RemoveFieldInput> request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(request);
        if (ReadVersion(request, edits: true, out long? read) is { } refused)
        {
            return ValueTask.FromResult<RequestResult>(refused);
        }

        long version = read!.Value;
        DesignerFieldTarget field = request.Target;
        return RecordAsync(services, request, field.WorkspaceId,
            async token =>
            {
                await services.Definitions.RemoveFieldAsync(field.WorkspaceId, field.DomainId, field.ConceptId, field.FieldId, version, token)
                    .ConfigureAwait(false);
                return true;
            },
            _ => new RequestMade([Removed(AddressOf(field), version)], Removal($"Field {field.FieldId} removed", request.Input.Reason)),
            cancellationToken);
    }
}
