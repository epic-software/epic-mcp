using Epic.Testing;
using Epic.Workspace;
using Epic.Workspace.Contracts;

namespace Epic.UnitTests;

/// <summary>
/// Exercises the checkout port promises on the fake used by checkout-policy tests.
/// </summary>
[InheritsTests]
public sealed class InMemoryWorkspaceCheckoutPortTests : WorkspaceCheckoutStoreContract
{
    private readonly InMemoryWorkspaceCheckoutStore _store = new();

    internal override Task PrepareAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _store.AddWorkspace(Workspace, WorkspaceCatalogScope.OrganizationId, "visible", "Visible");
        _store.AddWorkspace(OtherWorkspace, WorkspaceCatalogScope.OrganizationId, "hidden", "Hidden");
        return Task.CompletedTask;
    }

    internal override IWorkspaceCheckoutStore Open(WorkspaceAccess access) => _store.WithAccess(access);
}
