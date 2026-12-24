using Epic.Designer.Addresses;
using Epic.Designer.Contracts;
using Epic.Requests;

namespace Epic.Designer.Requests;

/// <summary>
/// The request type <c>designer.register_git_source</c>: registers a hosted repository as a PC resolved it, or gives the
/// registered source its current labels.
/// </summary>
/// <remarks>
/// It carries no version. The provider's own ID identifies the repository and the provider owns the labels, so the
/// latest registration is right. Its effect always names the source, also when nothing changed.
/// </remarks>
public sealed class RegisterGitSourceRequest() : DesignerEvidenceRequestType<DesignerWorkspaceTarget, RegisterGitSourceInput>(TypeName, "workspace")
{
    /// <summary>
    /// The name of the request type.
    /// </summary>
    public const string TypeName = DesignerRequestTypes.Module + ".register_git_source";

    /// <inheritdoc/>
    protected override DesignerWorkspaceTarget? ReadTarget(string address) => DesignerAddress.ReadWorkspace(address);

    /// <inheritdoc/>
    protected override string AddressOf(DesignerWorkspaceTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return DesignerAddress.OfWorkspace(target.WorkspaceId);
    }

    /// <inheritdoc/>
    protected override ValueTask<RequestResult> RunAsync(DesignerRequestOperations services,
        RequestCall<DesignerWorkspaceTarget, RegisterGitSourceInput> request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(request);
        RegisterGitSourceInput input = request.Input;
        string author = "";
        if ((ReadAddress(input.ServiceUrl, "serviceUrl", out Uri service) ?? ReadAuthor(services, request, out author)) is { } refused)
        {
            return ValueTask.FromResult<RequestResult>(refused);
        }

        IDesignerSourceRecords sources = Registered(services.Sources);
        Guid workspaceId = request.Target.WorkspaceId;
        var source = new ResolvedGitSource(input.Provider, service, input.Organization, input.NativeRepositoryId, input.RepositoryLocator,
            input.RepositoryName);
        return RecordAsync(services, request, workspaceId, token => sources.RegisterAsync(workspaceId, source, author, token),
            saved => new RequestMade([new RequestEffect(DesignerEffects.Registered, DesignerAddress.OfSource(workspaceId, saved.Id))],
                $"Git source {saved.RepositoryLocator} is registered."),
            cancellationToken);
    }
}
