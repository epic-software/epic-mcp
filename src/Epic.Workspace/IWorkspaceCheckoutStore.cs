using Epic.Workspace.Contracts;
using Epic.Workspace.Domain;
using WorkspaceAggregate = Epic.Workspace.Domain.Workspace;

namespace Epic.Workspace;

/// <summary>
/// Runs one checkout use case against a workspace and its repositories as storage holds them.
/// </summary>
/// <remarks>
/// A read sees one committed snapshot. A write loads the aggregates, lets the caller decide through
/// them, and commits what the caller saved, all under the storage writer lock, so a decision cannot go
/// stale between its check and its commit. Nothing is stored when the lambda throws. Keep Git and the
/// network out of both lambdas: a write holds the writer lock of the whole database. Both operations
/// can throw <see cref="WorkspaceStorageException"/>.
/// </remarks>
public interface IWorkspaceCheckoutStore
{
    /// <summary>
    /// Runs a read against one committed snapshot.
    /// </summary>
    /// <param name="read">The use case. The reader is valid only inside this call.</param>
    /// <param name="cancellationToken">Cancels the storage reads.</param>
    /// <returns>What the use case returned.</returns>
    T Read<T>(Func<IWorkspaceCheckoutReader, T> read, CancellationToken cancellationToken);

    /// <summary>
    /// Runs a use case and commits what it saved atomically.
    /// </summary>
    /// <param name="write">The use case. The writer is valid only inside this call.</param>
    /// <param name="cancellationToken">Cancels the storage operation before commit.</param>
    /// <returns>What the use case returned.</returns>
    T Write<T>(Func<IWorkspaceCheckoutWriter, T> write, CancellationToken cancellationToken);
}

/// <summary>
/// Rebuilds the aggregates a checkout use case decides with.
/// </summary>
/// <remarks>
/// An implementation applies the host's workspace limit itself. Within one operation a repository is
/// rebuilt once: every method hands out the same instance for the same repository identity.
/// </remarks>
public interface IWorkspaceCheckoutReader
{
    /// <summary>
    /// Loads one workspace with its assignments and their repositories.
    /// </summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <returns>The workspace, or null when it is unknown or outside the host's workspace limit.</returns>
    WorkspaceCheckouts? Find(Guid workspaceId);

    /// <summary>
    /// Loads the retained repositories that could be the same repository as a candidate.
    /// </summary>
    /// <param name="candidate">An unassigned repository whose primary remote, if any, names the origin of a clone.</param>
    /// <returns>
    /// Every repository of the candidate's organization that has a remote on the connection of the
    /// candidate's primary remote, or a remote with the same clone address. Empty when the candidate has no
    /// remote. A repository that a workspace holds carries its <see cref="GitRepository.Assignment"/>, also
    /// when that workspace is outside the host's workspace limit.
    /// </returns>
    /// <remarks>This is a coarse filter. <see cref="RepositoryRelink"/> decides which repository, if any, the candidate is.</remarks>
    GitRepository[] SharingRemote(GitRepository candidate);

    /// <summary>
    /// Finds a provider connection that the workspace uses.
    /// </summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="connectionId">The connection.</param>
    /// <returns>
    /// The connection, or null when the workspace does not use it, or is unknown or outside the host's
    /// workspace limit.
    /// </returns>
    ProviderConnection? FindConnection(Guid workspaceId, Guid connectionId);

    /// <summary>
    /// Loads every checkout operation that is retained for a workspace, whichever host began it.
    /// </summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <returns>
    /// The running and the failed operations, ordered by checkout name key. Empty when there are none, or
    /// when the workspace is unknown or outside the host's workspace limit.
    /// </returns>
    /// <remarks>Abandoned and expired operations are included. <see cref="CheckoutOperation"/> decides what each one still means.</remarks>
    CheckoutOperation[] Operations(Guid workspaceId);

    /// <summary>
    /// Gives the incomplete checkout deletions that still require recovery in this workspace.
    /// </summary>
    CheckoutDeletionIntent[] Deletions(Guid workspaceId);

    /// <summary>
    /// Loads verified link intents that survive a host's lease or restart.
    /// </summary>
    CheckoutLinkIntent[] Links(Guid workspaceId);
}

/// <summary>
/// Stores what a checkout use case decided through the aggregates.
/// </summary>
/// <remarks>
/// Each method stores the state the aggregate has when it is called and judges nothing. Pass only
/// aggregates that this writer handed out, or a new repository for <see cref="AddAssignment"/>.
/// </remarks>
public interface IWorkspaceCheckoutWriter : IWorkspaceCheckoutReader
{
    /// <summary>Stages provider membership in the transaction that admits a verified Link.</summary>
    ProviderConnection RegisterConnection(WorkspaceProviderConnection endpoint);

    /// <summary>
    /// Writes a deletion intent or advances its phase in the same transaction as the assignment release.
    /// </summary>
    void SaveDeletion(CheckoutDeletionIntent deletion);

    /// <summary>
    /// Forgets a deletion after all of its moves have been reconciled.
    /// </summary>
    void RemoveDeletion(CheckoutDeletionIntent deletion);

    /// <summary>
    /// Retains the clone's identity before it becomes visible to Sync.
    /// </summary>
    void AddLink(CheckoutLinkIntent link);

    /// <summary>
    /// Clears a link intent at assignment commit or explicit abandonment.
    /// </summary>
    void RemoveLink(CheckoutLinkIntent link);

    /// <summary>
    /// Stores the assignment a repository has now, and the repository with its remotes when it is not retained yet.
    /// </summary>
    /// <param name="repository">A repository that a loaded workspace has just been assigned.</param>
    void AddAssignment(GitRepository repository);

    /// <summary>
    /// Stores the placement an assignment has now.
    /// </summary>
    /// <param name="assignment">An assignment of a workspace this writer loaded.</param>
    void SavePlacement(WorkspaceRepository assignment);

    /// <summary>
    /// Removes an assignment and keeps its repository with every remote.
    /// </summary>
    /// <param name="assignment">The assignment as it was before the workspace released it.</param>
    void RemoveAssignment(WorkspaceRepository assignment);

    /// <summary>
    /// Stores the remotes a retained repository has now, each in its retained position.
    /// </summary>
    /// <param name="repository">A repository this writer handed out.</param>
    void SaveRemotes(GitRepository repository);

    /// <summary>
    /// Stores a checkout operation as it is now: a new one is added, a retained one takes its heartbeat and failure.
    /// </summary>
    /// <param name="operation">A new operation, or one that <see cref="IWorkspaceCheckoutReader.Operations"/> of this writer handed out.</param>
    /// <remarks>
    /// A workspace retains one operation per checkout name key. Remove the retained operation of a name in
    /// the same write before a new one for that name is stored.
    /// </remarks>
    void Save(CheckoutOperation operation);

    /// <summary>
    /// Removes a retained checkout operation, which frees its checkout name.
    /// </summary>
    /// <param name="operation">An operation that <see cref="IWorkspaceCheckoutReader.Operations"/> of this writer handed out.</param>
    void Remove(CheckoutOperation operation);
}

/// <summary>
/// Holds one workspace with the repositories assigned to it, as one operation loaded them.
/// </summary>
/// <param name="workspace">The rebuilt workspace.</param>
/// <param name="repositories">The assigned repositories, ordered by checkout name and then by identity.</param>
public sealed class WorkspaceCheckouts(WorkspaceAggregate workspace, IReadOnlyList<GitRepository> repositories)
{
    /// <summary>
    /// The workspace, with its folder and every assignment.
    /// </summary>
    public WorkspaceAggregate Workspace { get; } = workspace;

    /// <summary>
    /// The repositories that were assigned when the workspace was loaded, ordered by checkout name and then by identity.
    /// </summary>
    /// <remarks>Each carries its <see cref="GitRepository.Assignment"/>. The list does not follow later assignments or releases.</remarks>
    public IReadOnlyList<GitRepository> Repositories { get; } = repositories;

    /// <summary>
    /// Finds one of the loaded repositories.
    /// </summary>
    /// <param name="repositoryId">The repository identity.</param>
    /// <returns>The repository, or null when it was not assigned to the workspace when it was loaded.</returns>
    public GitRepository? Find(Guid repositoryId) => Repositories.FirstOrDefault(repository => repository.Id == repositoryId);
}
