using Epic.Designer.Addresses;
using Epic.Designer.Contracts;
using Epic.Requests;

namespace Epic.Designer.Requests;

/// <summary>
/// The request type <c>designer.redact_implementation_update</c>: removes the source text of one code location of an
/// assessment, or of all of them, and keeps the rest of the assessment.
/// </summary>
/// <remarks>
/// It carries no version: it states that the text is not there. The record of the request keeps who asked for it and when,
/// and the receipt names the person. Whoever may record an assessment may also redact one, because source text that was
/// sent by mistake has to go quickly and Designer has no action for an administrator.
/// </remarks>
public sealed class RedactImplementationUpdateRequest()
    : DesignerEvidenceRequestType<DesignerUpdateTarget, RedactImplementationUpdateInput>(TypeName, "implementation update")
{
    /// <summary>
    /// The name of the request type.
    /// </summary>
    public const string TypeName = DesignerRequestTypes.Module + ".redact_implementation_update";

    /// <inheritdoc/>
    protected override DesignerUpdateTarget? ReadTarget(string address) => DesignerAddress.ReadUpdate(address);

    /// <inheritdoc/>
    protected override string AddressOf(DesignerUpdateTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return DesignerAddress.OfUpdate(target.WorkspaceId, target.UpdateId);
    }

    /// <inheritdoc/>
    protected override ValueTask<RequestResult> RunAsync(DesignerRequestOperations services,
        RequestCall<DesignerUpdateTarget, RedactImplementationUpdateInput> request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(request);
        if (ReadAuthor(services, request, out string author) is { } refused)
        {
            return ValueTask.FromResult<RequestResult>(refused);
        }

        IDesignerEvidenceRecords evidence = Registered(services.Evidence);
        DesignerUpdateTarget target = request.Target;
        return RecordAsync(services, request, target.WorkspaceId, token =>
            {
                ReasonOf(request.Input.Reason);
                return evidence.RedactAsync(target.WorkspaceId, target.UpdateId, request.Input.Location, token);
            },
            removed => removed == 0
                ? new([], "Nothing changed: the source text was left out before.")
                : new([new RequestEffect(DesignerEffects.Redacted, AddressOf(target))],
                    Removal($"Source text of {removed} code location{(removed == 1 ? "" : "s")} removed by {author}", request.Input.Reason)),
            cancellationToken);
    }
}
