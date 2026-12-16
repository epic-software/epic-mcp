using Epic.Designer.Addresses;
using Epic.Designer.Contracts;
using Epic.Requests;

namespace Epic.Designer.Requests;

/// <summary>
/// The request type <c>designer.save_domain</c>: creates a domain in a workspace, or edits a domain at the version
/// that was read.
/// </summary>
/// <remarks>
/// The address of a workspace creates a domain, which gets its ID from the service; the address of a domain edits it
/// and needs <c>expectedVersion</c>. The service compares that version and refuses a stale edit.
/// </remarks>
public sealed class SaveDomainRequest()
    : DesignerRequestType<DesignerSaveTarget<DesignerWorkspaceTarget, DesignerDomainTarget>, SaveDomainInput>(TypeName, "workspace or domain")
{
    /// <summary>
    /// The name of the request type.
    /// </summary>
    public const string TypeName = DesignerRequestTypes.Module + ".save_domain";

    /// <inheritdoc/>
    public override IReadOnlyList<RequestPrecondition> Preconditions => OptionalVersion;

    /// <inheritdoc/>
    protected override DesignerSaveTarget<DesignerWorkspaceTarget, DesignerDomainTarget>? ReadTarget(string address) =>
        DesignerSaveTarget<DesignerWorkspaceTarget, DesignerDomainTarget>.Read(address, DesignerAddress.ReadWorkspace, DesignerAddress.ReadDomain);

    /// <inheritdoc/>
    protected override string AddressOf(DesignerSaveTarget<DesignerWorkspaceTarget, DesignerDomainTarget> target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return target.Item is { } domain
            ? DesignerAddress.OfDomain(domain.WorkspaceId, domain.DomainId)
            : DesignerAddress.OfWorkspace(target.Scope!.WorkspaceId);
    }

    /// <inheritdoc/>
    protected override ValueTask<RequestResult> RunAsync(DesignerRequestOperations services,
        RequestCall<DesignerSaveTarget<DesignerWorkspaceTarget, DesignerDomainTarget>, SaveDomainInput> request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(request);
        if (ReadVersion(request, request.Target.Edits, out long? version) is { } refused)
        {
            return ValueTask.FromResult<RequestResult>(refused);
        }

        DesignerDomainTarget? edited = request.Target.Item;
        Guid workspaceId = edited?.WorkspaceId ?? request.Target.Scope!.WorkspaceId;
        SaveDomainInput input = request.Input;
        var domain = new DomainInput(input.Name, input.Purpose, input.Scope, input.Exclusions, input.Notes, input.ReviewStatus, version);
        return RecordAsync(services, request, workspaceId,
            token => services.Definitions.SaveDomainAsync(workspaceId, edited?.DomainId, domain, token),
            saved =>
            {
                string address = DesignerAddress.OfDomain(workspaceId, saved.Id);
                return edited is null
                    ? new RequestMade([Created(address, saved.Version)], $"Context {saved.Name} created.")
                    : new RequestMade([Revised(address, version, saved.Version)], $"Context {saved.Name} changed.");
            },
            cancellationToken);
    }
}
