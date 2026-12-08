using Epic.Workspace.Contracts;
using Epic.Workspace.Domain;

namespace Epic.Workspace;

/// <summary>
/// Reconciles the filesystem rename and catalog assignment of a provider-verified checkout.
/// </summary>
internal sealed class CheckoutLinkRecovery(IWorkspaceCheckoutStore store, IWorkspaceCheckoutFiles files, CheckoutOperations operations)
{
    internal const string PendingMessage = "Epic could not verify the checkout for this pending link. Move it out of the managed repositories folder, then retry Link or use workspace_repository_link_abandon.";

    /// <summary>
    /// Looks up a publication by the same portable name reservation used by checkout operations.
    /// </summary>
    internal static CheckoutLinkIntent? Find(IWorkspaceCheckoutReader reader, Guid workspaceId, string name) =>
        reader.Links(workspaceId).SingleOrDefault(link => CheckoutOperation.NameKey(link.CheckoutName) == CheckoutOperation.NameKey(name));

    /// <summary>
    /// Uses the catalog's retained identity and a verified source to seal publication before the rename.
    /// </summary>
    internal CheckoutLinkIntent Prepare(CheckoutOperation operation, WorkspaceLayout layout, GitRepository candidate,
        CheckoutLinkIntent? previous, CancellationToken cancellationToken)
    {
        CheckoutCloneProof proof = files.SealClone(layout, operation.Id);
        return operations.WriteHeld(operation, layout, writer =>
        {
            if (Find(writer, operation.WorkspaceId, operation.CheckoutName) != previous)
            {
                throw new WorkspaceWorktreeException(PendingMessage);
            }

            (RepositoryLinkStatus status, Guid? plannedId, bool relinksExisting) =
                RepositoryTracking.Plan(writer, operation.WorkspaceId, layout, operation.CheckoutName, candidate);
            if (status != RepositoryLinkStatus.Ready || plannedId is not { } repositoryId)
            {
                throw new WorkspaceWorktreeException(RepositorySync.Failure(status));
            }

            if (previous is not null && (previous.RepositoryId != repositoryId || previous.RelinksExisting && !relinksExisting))
            {
                throw new WorkspaceWorktreeException(PendingMessage);
            }

            RepositoryRemote remote = candidate.PrimaryRemote!;
            HostedRepositoryTarget target = remote.HostedTarget!;
            var link = new CheckoutLinkIntent(operation.Id, operation.WorkspaceId, operation.CheckoutName, layout.Folder,
                repositoryId, relinksExisting, target.ConnectionId, target.Identity!, remote.CloneUrl,
                target.RepositoryLocator, candidate.ShortName, proof);
            if (previous is not null)
            {
                writer.RemoveLink(previous);
            }

            writer.AddLink(link);
            return link;
        }, cancellationToken);
    }

    /// <summary>
    /// Checks the destination against the verified publication while its checkout gate is held.
    /// </summary>
    internal CheckoutLinkDestination Inspect(WorkspaceLayout layout, CheckoutLinkIntent link) =>
        string.Equals(layout.Folder, link.Folder, StringComparison.Ordinal) ? files.InspectLink(layout, link) : CheckoutLinkDestination.Conflict;

    /// <summary>
    /// Completes the catalog assignment and consumes the intent as one commit.
    /// </summary>
    internal RepositoryLinkResult Complete(CheckoutOperation operation, WorkspaceLayout layout, CheckoutLinkIntent link, CancellationToken token)
    {
        try
        {
            return operations.WriteHeld(operation, layout, Assign, token);
        }
        catch (WorkspaceStorageException error) when (error.OutcomeUnknown)
        {
            // The assignment and intent are committed together, so either both changes are observable or neither is.
            bool committed = store.Read(reader => Find(reader, link.WorkspaceId, link.CheckoutName) is null
                && reader.Find(link.WorkspaceId) is { } current
                && string.Equals(current.Workspace.Folder, link.Folder, StringComparison.Ordinal)
                && current.Find(link.RepositoryId)?.Assignment is { Placement.IsManaged: true } assignment
                && RepositorySelection.NameEquals(assignment.CheckoutName, link.CheckoutName), token);
            if (!committed)
            {
                throw;
            }

            return new(RepositoryLinkStatus.Linked, link.RepositoryId);
        }

        RepositoryLinkResult Assign(IWorkspaceCheckoutWriter writer)
        {
            if (Find(writer, operation.WorkspaceId, operation.CheckoutName) != link || Inspect(layout, link) != CheckoutLinkDestination.Verified)
            {
                throw new WorkspaceWorktreeException(PendingMessage);
            }

            ProviderConnection connection = writer.FindConnection(link.WorkspaceId, link.ConnectionId)
                ?? throw new WorkspaceWorktreeException(RepositorySync.Failure(RepositoryLinkStatus.Changed));
            var candidate = new GitRepository(link.RepositoryId, connection.OrganizationId,
                connection.Provider == RemoteProvider.GitHub ? RepositoryOrigin.GitHub : RepositoryOrigin.AzureDevOps, link.ShortKey);
            candidate.LinkHostedRemote(link.CloneUrl, connection, link.Locator, link.Identity);
            RepositoryLinkResult result = RepositoryTracking.Track(writer, link.WorkspaceId, layout, link.CheckoutName, candidate, link);
            if (result.Status is not (RepositoryLinkStatus.Linked or RepositoryLinkStatus.AlreadyLinked))
            {
                throw new WorkspaceWorktreeException(RepositorySync.Failure(result.Status));
            }

            writer.RemoveLink(link);
            return result;
        }
    }

    /// <summary>
    /// Allows the operator to release the pending identity once the destination has been moved out of the managed folder.
    /// </summary>
    internal Task<bool> AbandonAsync(Guid workspaceId, string name, CancellationToken cancellationToken)
    {
        if (!WorkspaceLayout.IsManagedCheckoutName(name))
        {
            throw new WorkspaceWorktreeException("Choose a portable checkout name that does not start with a period.");
        }

        WorkspaceCheckouts current = store.Read(reader => RepositorySelection.Require(reader, workspaceId), cancellationToken);
        WorkspaceLayout layout = RepositorySelection.Layout(current.Workspace);
        return operations.RunReservedAsync(workspaceId, name, (operation, token) => Task.FromResult(
            operations.WriteHeld(operation, layout, writer =>
            {
                if (Find(writer, workspaceId, name) is not { } link)
                {
                    return false;
                }

                if (Inspect(layout, link) != CheckoutLinkDestination.Missing)
                {
                    throw new WorkspaceWorktreeException("Move the checkout out of the managed repositories folder before abandoning its link.");
                }

                writer.RemoveLink(link);
                return true;
            }, token)), cancellationToken, layout);
    }

    /// <summary>
    /// Ensures a retry names the same provider repository as the original publication.
    /// </summary>
    internal static bool Matches(CheckoutLinkIntent link, string name, GitRepository candidate) =>
        RepositorySelection.NameEquals(link.CheckoutName, name)
        && candidate.PrimaryRemote?.HostedTarget is { Identity: { } identity } target
        && target.ConnectionId == link.ConnectionId && link.Identity.HasSameNativeId(identity);
}
