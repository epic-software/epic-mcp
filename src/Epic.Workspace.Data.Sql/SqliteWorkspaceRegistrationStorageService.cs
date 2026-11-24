using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Sql.RowMappers;
using Epic.Workspace.Data.Sql.Rows;
using Epic.Workspace.Data.Sql.Stores;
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
internal sealed class SqliteWorkspaceRegistrationStorageService(WorkspaceUnitOfWork unitOfWork, WorkspaceAccess access) : IWorkspaceRegistrationStorageService
{
    private readonly Guid[]? _permitted = access.Workspaces?.ToArray();

    /// <summary>
    /// Includes empty workspaces and the repository identities needed to register evidence.
    /// </summary>
    /// <param name="organizationId">The organization whose registered workspaces are requested.</param>
    /// <returns>Workspaces ordered by name and identity, with repositories ordered by their normalized checkout name.</returns>
    public RegisteredWorkspace[] List(Guid organizationId) => unitOfWork.Read(
        db => new WorkspaceStore(db).ListWithCheckouts(organizationId, _permitted).Select(RegistrationRowMapper.ToRegistered).ToArray(),
        CancellationToken.None);

    /// <summary>
    /// Resolves one registered checkout without exposing paths outside the installation and workspace.
    /// </summary>
    /// <param name="organizationId">The required installation organization.</param>
    /// <param name="workspaceId">The required workspace membership.</param>
    /// <param name="repositoryId">The registered repository identity.</param>
    /// <returns>The retained path, or null when membership or a path is absent or the path names a remote or device location.</returns>
    /// <remarks>
    /// The caller runs Git in the returned path. A stored path is judged again here, without touching
    /// the filesystem, so a database file cannot direct Git to a UNC, WebDAV or device location.
    /// </remarks>
    public string? CheckoutPath(Guid organizationId, Guid workspaceId, Guid repositoryId)
    {
        if (!access.Allows(workspaceId))
        {
            return null;
        }

        string? stored = unitOfWork.Read(
            db => new RepositoryStore(db).FindCheckoutPath(organizationId, workspaceId, repositoryId),
            CancellationToken.None);
        return PublishedCheckoutPath.From(stored);
    }

    /// <summary>
    /// Commits the aggregate and its checkouts together and recognizes an identical retry.
    /// </summary>
    /// <param name="workspace">The admitted workspace with its repository assignments.</param>
    /// <param name="checkouts">Paths and optional labels keyed by every assigned repository identity.</param>
    /// <param name="cancellationToken">Cancels before admission, before the save and before the commit.</param>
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

        using WorkspaceDbContext db = unitOfWork.BeginWrite(cancellationToken);
        var workspaces = new WorkspaceStore(db);
        WorkspaceRow? retained = workspaces.FindWithCheckouts(workspace.Id);
        if (retained is not null)
        {
            bool replay = IsReplay(retained, workspace, checkouts);
            cancellationToken.ThrowIfCancellationRequested();
            return replay;
        }

        workspaces.Add(RegistrationRowMapper.ToRow(workspace, checkouts));
        WorkspaceUnitOfWork.SaveAndCommit(db, cancellationToken);
        return true;
    }

    // The retained registration answers a retry only when it holds exactly what the retry asks for.
    private static bool IsReplay(WorkspaceRow retained, WorkspaceAggregate workspace, IReadOnlyDictionary<Guid, (string Path, string? ShortName)> checkouts)
    {
        if (retained.OrganizationId != workspace.OrganizationId || retained.Code != workspace.Code || retained.Name != workspace.Name)
        {
            return false;
        }

        HashSet<(string? Path, string Name, string? ShortName)> stored = retained.Checkouts
            .Select(checkout => (checkout.CheckoutPath, checkout.CheckoutName,
                LoadedNavigation.Require(checkout.Repository, nameof(checkout.Repository)).ShortName))
            .ToHashSet();
        return stored.SetEquals(workspace.Repositories.Select(checkout =>
            ((string?)checkouts[checkout.RepositoryId].Path, checkout.CheckoutName, checkouts[checkout.RepositoryId].ShortName)));
    }
}
