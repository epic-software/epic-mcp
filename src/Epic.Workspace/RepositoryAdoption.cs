using Epic.Workspace.Contracts;
using Epic.Workspace.Domain;

namespace Epic.Workspace;

/// <summary>
/// Verifies the source of a managed candidate before moving an assignment to it.
/// </summary>
internal sealed class RepositoryAdoption(IWorkspaceCheckoutStore store, IWorkspaceCheckoutFiles files, CheckoutOperations operations,
    IWorkspaceCheckoutOriginReader origins, IWorkspaceProviderConnectionReader connections, IEnumerable<IWorkspaceHostedRepositoryResolver> resolvers)
{
    private const string Changed = "The repository changed. Refresh the repository list and try again.";
    private const string NoClone = "No matching clone is available in the workspace repositories folder.";

    /// <summary>
    /// Gives the selected repository's eligibility without acquiring a write reservation.
    /// </summary>
    internal async Task<RepositoryAdoptionPreview> PreviewAsync(Guid workspaceId, Guid repositoryId, CancellationToken cancellationToken)
    {
        WorkspaceCheckouts snapshot = store.Read(reader => RepositorySelection.Require(reader, workspaceId), cancellationToken);
        GitRepository repository = RepositorySelection.Repository(snapshot, repositoryId);
        Inspection result = await InspectAsync(snapshot, repository, cancellationToken).ConfigureAwait(false);
        return result switch
        {
            Verified => new(true, null),
            Refused refused => new(false, refused.Reason)
        };
    }

    /// <summary>
    /// Verifies the evidence again under the checkout reservation before changing placement.
    /// </summary>
    internal Task<bool> AdoptAsync(Guid workspaceId, Guid repositoryId, CancellationToken cancellationToken)
    {
        WorkspaceCheckouts snapshot = store.Read(reader => RepositorySelection.Require(reader, workspaceId), cancellationToken);
        WorkspaceLayout layout = RepositorySelection.Layout(snapshot.Workspace);
        GitRepository repository = RepositorySelection.Repository(snapshot, repositoryId);
        WorkspaceRepository assignment = repository.Assignment!;
        return operations.RunReservedAsync(workspaceId, assignment.CheckoutName, async (operation, token) =>
        {
            Inspection result = await InspectAsync(snapshot, repository, token).ConfigureAwait(false);
            if (result is Refused refused)
            {
                throw new WorkspaceWorktreeException(refused.Reason);
            }

            var verified = (Verified)result;
            if (!string.Equals(verified.ManagedOrigin, await origins.ReadAsync(verified.ManagedPath, token).ConfigureAwait(false), StringComparison.Ordinal)
                || verified.External is { } original && !string.Equals(original.Origin,
                    await origins.ReadAsync(original.Path, token).ConfigureAwait(false), StringComparison.Ordinal))
            {
                throw new WorkspaceWorktreeException(Changed);
            }

            HostedRepositoryTarget? pinned = HostedCheckoutOrigin.PinnedTarget(repository);
            return operations.WriteHeld(operation, layout, writer =>
            {
                if (RepositorySelection.Unchanged(writer, snapshot, assignment) is not { } held
                    || HostedCheckoutOrigin.PinnedTarget(held.Repository) != pinned
                    || !SameOrigin(held.Repository.PrimaryRemote, repository.PrimaryRemote)
                    || pinned is not null && writer.FindConnection(workspaceId, pinned.ConnectionId) is null
                    || !files.IsManagedCheckout(layout, verified.ManagedPath))
                {
                    throw new WorkspaceWorktreeException(Changed);
                }

                writer.SavePlacement(held.Workspace.Adopt(repositoryId));
                return true;
            }, token, Changed);
        }, cancellationToken, layout);
    }

    private async Task<Inspection> InspectAsync(WorkspaceCheckouts snapshot, GitRepository repository, CancellationToken token)
    {
        WorkspaceRepository assignment = repository.Assignment!;
        if (snapshot.Workspace.Layout is not { } layout || assignment.Placement.IsManaged
            || !WorkspaceLayout.IsManagedCheckoutName(assignment.CheckoutName))
        {
            return new Refused(NoClone);
        }

        string managedPath = layout.MainCheckoutPath(assignment.CheckoutName);
        if (!files.IsManagedCheckout(layout, managedPath))
        {
            return new Refused(NoClone);
        }

        if (await origins.ReadAsync(managedPath, token).ConfigureAwait(false) is not { } managedOrigin)
        {
            return new Refused("The managed clone has no readable Git origin.");
        }

        if (HostedCheckoutOrigin.PinnedTarget(repository) is { Identity: { } identity } pinned)
        {
            WorkspaceProviderConnection? connection = connections.Find(snapshot.Workspace.Id, pinned.ConnectionId, token);
            try
            {
                if (connection is not null && await HostedCheckoutOrigin.ResolveAsync(resolvers, connection, managedOrigin, token)
                        .ConfigureAwait(false) is { } matched
                    && identity.HasSameNativeId(matched.Identity.Provider, matched.Identity.NativeRepositoryId))
                {
                    return new Verified(managedPath, managedOrigin, null);
                }
            }
            catch (WorkspaceProviderException)
            {
                // A failed provider observation cannot prove a match.
            }

            return new Refused("The managed clone could not be verified against the retained provider repository.");
        }

        if (repository.IsHosted || CheckoutOriginAddress.Parse(managedOrigin) is not { } managedAddress)
        {
            return new Refused("The managed clone's origin cannot be verified.");
        }

        if (repository.PrimaryRemote is { } retained)
        {
            return retained.CloneUrl == managedAddress ? new Verified(managedPath, managedOrigin, null) : DifferentOrigins();
        }

        if (snapshot.Workspace.CheckoutPath(repository.Id) is not { } externalPath || !files.IsCheckout(externalPath))
        {
            return new Refused("The original checkout is unavailable, so Epic cannot verify the managed clone.");
        }

        string? externalOrigin = await origins.ReadAsync(externalPath, token).ConfigureAwait(false);
        if (CheckoutOriginAddress.Parse(externalOrigin) is not { } externalAddress)
        {
            return new Refused("The original checkout has no Git origin Epic can verify.");
        }

        return externalAddress == managedAddress
            ? new Verified(managedPath, managedOrigin, new(externalPath, externalOrigin!))
            : DifferentOrigins();
    }

    private static bool SameOrigin(RepositoryRemote? left, RepositoryRemote? right) =>
        left?.CloneUrl == right?.CloneUrl && left?.HostedTarget == right?.HostedTarget;

    private static Refused DifferentOrigins() => new("The managed clone and the original repository have different Git origins.");

    private closed record class Inspection;
    private sealed record Refused(string Reason) : Inspection;
    private sealed record Verified(string ManagedPath, string ManagedOrigin, ExternalOrigin? External) : Inspection;
    private sealed record ExternalOrigin(string Path, string Origin);
}

/// <summary>
/// Gives the adoption decision and a safe explanation if the assignment cannot be changed.
/// </summary>
/// <param name="Eligible">Whether the managed clone matches the repository.</param>
/// <param name="Reason">Why the managed clone could not be verified, or null when it matched.</param>
public sealed record RepositoryAdoptionPreview(bool Eligible, string? Reason);
