using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Sql.RowMappers;
using Epic.Workspace.Data.Sql.Rows;
using Epic.Workspace.Data.Sql.Stores;
using Epic.Workspace.Domain;
using WorkspaceAggregate = Epic.Workspace.Domain.Workspace;

namespace Epic.Workspace.Data.Sql;

/// <summary>
/// Retains workspace registrations and their checkouts in SQLite.
/// </summary>
/// <remarks>
/// Registration retains Local provenance and excludes remote and branch inventories. The caller admits
/// existing checkout paths; this adapter does not validate filesystem contents, clone repositories or
/// apply migrations. Workspaces outside the operator's limit are not listed, resolve no checkout path and
/// cannot be registered. Instances hold no mutable state and are safe for concurrent calls.
/// </remarks>
/// <param name="unitOfWork">Runs each operation with its own context.</param>
/// <param name="access">The operator's workspace limit applied to every read and registration.</param>
/// <param name="files">Admits a preconfigured folder using the same filesystem check as Settings.</param>
internal sealed class SqliteWorkspaceRegistrationStorageService(WorkspaceUnitOfWork unitOfWork, WorkspaceAccess access, IWorkspaceFolderFiles? files)
    : IWorkspaceRegistrationStorageService, IWorkspaceCheckoutLookup
{
    private readonly Guid[]? _permitted = access.Workspaces?.ToArray();

    /// <inheritdoc />
    public bool CanCreateWorkspace => !access.IsRestricted;

    /// <summary>
    /// Includes empty workspaces and the repository identities needed to register evidence.
    /// </summary>
    /// <param name="organizationId">The organization whose registered workspaces are requested.</param>
    /// <param name="cancellationToken">Cancels enumeration of the registrations.</param>
    /// <returns>Workspaces ordered by name and identity, with repositories ordered by their normalized checkout name.</returns>
    public RegisteredWorkspace[] List(Guid organizationId, CancellationToken cancellationToken = default) => unitOfWork.Read(
        db => new WorkspaceStore(db).ListRegistered(organizationId, _permitted, cancellationToken),
        cancellationToken);

    /// <summary>
    /// Resolves one registered checkout without exposing paths outside the installation and workspace.
    /// </summary>
    /// <param name="organizationId">The required installation organization.</param>
    /// <param name="workspaceId">The required workspace membership.</param>
    /// <param name="repositoryId">The registered repository identity.</param>
    /// <returns>
    /// The retained path, or the managed path below the workspace folder when none is retained. Null when
    /// membership is absent, when neither a path nor a folder is stored, or when the stored value names a
    /// remote or device location.
    /// </returns>
    /// <remarks>
    /// The caller runs Git in the returned path. A stored path and a stored folder are judged again here,
    /// without touching the filesystem, so a database file cannot direct Git to a UNC, WebDAV or device location.
    /// </remarks>
    public string? CheckoutPath(Guid organizationId, Guid workspaceId, Guid repositoryId)
    {
        if (!access.Allows(workspaceId))
        {
            return null;
        }

        StoredCheckout? stored = unitOfWork.Read(
            db => new RepositoryStore(db).FindCheckout(organizationId, workspaceId, repositoryId),
            CancellationToken.None);
        return PublishedCheckoutPath.From(stored);
    }

    /// <inheritdoc />
    public bool MatchesRegistration(WorkspaceAggregate workspace, IReadOnlyDictionary<Guid, (string Path, string? ShortName)> checkouts,
        CancellationToken cancellationToken) =>
        access.Allows(workspace.Id) && unitOfWork.Read(db =>
        {
            var workspaces = new WorkspaceStore(db);
            WorkspaceRow? retained = workspaces.Find(workspace.Id);
            return retained is not null && IsReplay(workspaces, retained, workspace, checkouts, cancellationToken);
        }, cancellationToken);

    /// <summary>
    /// Commits the aggregate and its checkouts together and recognizes an identical retry.
    /// </summary>
    /// <param name="workspace">The admitted workspace with its repository assignments.</param>
    /// <param name="checkouts">Paths and optional labels keyed by every assigned repository identity.</param>
    /// <param name="cancellationToken">Cancels admission, checkout processing, save or commit.</param>
    /// <returns>True for a commit or matching replay; false when the workspace identity has different retained registration data.</returns>
    /// <exception cref="WorkspaceSetupException">The host is limited to workspaces that do not include this one.</exception>
    /// <remarks>
    /// Replay compares organization, code, name and the set of path, checkout-name and short-name
    /// triples. String equality is ordinal. Candidate repository GUIDs do not participate in replay
    /// matching. The writer lock serializes the replay check with the inserts.
    /// Retrieve the retained catalog after success to obtain authoritative identities.
    /// </remarks>
    public bool TryRegister(WorkspaceAggregate workspace, IReadOnlyDictionary<Guid, (string Path, string? ShortName)> checkouts, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!access.Allows(workspace.Id))
        {
            throw new WorkspaceSetupException("This Epic host is limited to selected workspaces and cannot register another one.");
        }

        return unitOfWork.Write(db =>
        {
            var workspaces = new WorkspaceStore(db);
            WorkspaceRow? retained = workspaces.Find(workspace.Id);
            if (retained is not null)
            {
                return IsReplay(workspaces, retained, workspace, checkouts, cancellationToken);
            }

            if (workspace.Layout is { } layout
                && (files is null || !files.TryEnsureLayout(layout, workspaces.OtherFolders(workspace.Id, cancellationToken), cancellationToken)))
            {
                throw new WorkspaceSetupException("Epic could not reserve the workspace folder. Choose a folder that no workspace uses.");
            }

            workspaces.Add(RegistrationRowMapper.ToRow(workspace));
            foreach (WorkspaceRepository checkout in CancellableRows.Read(workspace.Repositories, cancellationToken))
            {
                WorkspaceRepositoryRow row = RegistrationRowMapper.ToCheckoutRow(workspace, checkout, checkouts[checkout.RepositoryId]);
                cancellationToken.ThrowIfCancellationRequested();
                workspaces.AddCheckout(row);
            }

            return true;
        }, cancellationToken);
    }

    // The retained registration answers a retry only when it holds exactly what the retry asks for.
    private static bool IsReplay(WorkspaceStore workspaces, WorkspaceRow retained, WorkspaceAggregate workspace,
        IReadOnlyDictionary<Guid, (string Path, string? ShortName)> checkouts, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (retained.OrganizationId != workspace.OrganizationId || retained.Code != workspace.Code || retained.Name != workspace.Name)
        {
            return false;
        }

        HashSet<(string? Path, string Name, string? ShortName)> stored = workspaces.RegistrationCheckouts(workspace.Id, cancellationToken);
        bool replay = stored.SetEquals(CancellableRows.Read(workspace.Repositories, cancellationToken).Select(checkout =>
        {
            (string path, string? shortName) = checkouts[checkout.RepositoryId];
            return ((string?)path, checkout.CheckoutName, shortName);
        }));
        cancellationToken.ThrowIfCancellationRequested();
        return replay;
    }
}
