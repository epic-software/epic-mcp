using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Sql.Rows;
using Epic.Workspace.Data.Sql.StoredFormats;
using Epic.Workspace.Data.Sql.Stores;
using Epic.Workspace.Domain;
using Microsoft.EntityFrameworkCore;
using WorkspaceAggregate = Epic.Workspace.Domain.Workspace;

namespace Epic.Workspace.Data.Sql;

/// <summary>
/// Rebuilds the Workspace aggregates of one checkout operation from its SQLite context and stages what the use case saves.
/// </summary>
/// <remarks>
/// Bound to the context of one operation and not safe for concurrent use. A workspace and a repository
/// are rebuilt once: every method hands out the same instance for the same identity, so what the use
/// case changed on an aggregate is what a later call sees. Nothing is judged when it is stored. A
/// retained value that an aggregate refuses is reported as <see cref="InvalidDataException"/>, which the
/// unit of work reports as a storage failure.
/// </remarks>
/// <param name="db">The operation-owned context. A write tracks the rows it reads, so a changed row is saved.</param>
/// <param name="access">The operator's workspace limit.</param>
/// <param name="cancellationToken">Cancels enumeration of the rows.</param>
internal sealed class WorkspaceCheckoutSession(WorkspaceDbContext db, WorkspaceAccess access, CancellationToken cancellationToken)
    : IWorkspaceCheckoutWriter
{
    private const string NotLoaded = "This operation did not load the aggregate it was asked to store.";

    private readonly Dictionary<Guid, WorkspaceCheckouts> _workspaces = [];
    private readonly Dictionary<Guid, GitRepository> _repositories = [];
    private readonly Dictionary<Guid, RepositoryRow> _repositoryRows = [];
    private readonly Dictionary<Guid, WorkspaceRepositoryRow> _assignmentRows = [];
    private readonly HashSet<Guid> _released = [];

    /// <inheritdoc/>
    /// <remarks>
    /// The assignments are read in checkout name order, then repository identity order, with their
    /// repositories and remotes in one query. A second call for the same workspace returns the first result.
    /// </remarks>
    public WorkspaceCheckouts? Find(Guid workspaceId)
    {
        if (_workspaces.TryGetValue(workspaceId, out WorkspaceCheckouts? known))
        {
            return known;
        }

        if (!access.Allows(workspaceId)
            || new WorkspaceStore(db).FindInOrganization(workspaceId, WorkspaceCatalogScope.OrganizationId) is not { } row)
        {
            return null;
        }

        IQueryable<WorkspaceRepositoryRow> assigned = db.WorkspaceRepositories
            .Where(checkout => checkout.WorkspaceId == workspaceId && checkout.OrganizationId == row.OrganizationId)
            .OrderBy(checkout => checkout.CheckoutName).ThenBy(checkout => checkout.RepositoryId)
            .Include(checkout => checkout.Repository!).ThenInclude(repository => repository.Remotes);
        WorkspaceRepositoryRow[] checkouts = CancellableRows.Read(assigned, cancellationToken).ToArray();
        WorkspaceCheckouts loaded = Rebuilt(() =>
        {
            var workspace = WorkspaceAggregate.Restore(row.WorkspaceId, row.OrganizationId, row.Code, row.Name, row.Folder);
            var repositories = new List<GitRepository>(checkouts.Length);
            foreach (WorkspaceRepositoryRow checkout in checkouts)
            {
                GitRepository repository = Repository(checkout.Repository
                    ?? throw new InvalidDataException("A retained Workspace checkout has no repository."));
                // The loaded workspace owns the reservation from here on, also of a repository that was rebuilt before it.
                workspace.RestoreAssignment(repository, checkout.CheckoutName, CheckoutPlacement.Restore(checkout.CheckoutPath));
                _assignmentRows[checkout.RepositoryId] = checkout;
                repositories.Add(repository);
            }

            return new WorkspaceCheckouts(workspace, repositories);
        });
        _workspaces.Add(workspaceId, loaded);
        return loaded;
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Two set queries read the matching repositories with their remotes and the assignments that hold
    /// them, in repository identity order. The host's workspace limit does not apply: a repository that a
    /// hidden workspace holds must still be known as taken. A repository this operation already handed out
    /// keeps the assignment it has in memory.
    /// </remarks>
    public GitRepository[] SharingRemote(GitRepository candidate)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        if (candidate.PrimaryRemote is not { } origin)
        {
            return [];
        }

        Guid organization = candidate.OrganizationId;
        string cloneUrl = origin.CloneUrl.AbsoluteUri;
        IQueryable<RepositoryRemoteRow> scoped = db.RepositoryRemotes.Where(remote => remote.OrganizationId == organization);
        IQueryable<RepositoryRemoteRow> sharing = scoped.Where(remote => remote.CloneUrl == cloneUrl);
        if (origin.HostedTarget is { } target)
        {
            Guid connection = target.ConnectionId;
            sharing = scoped.Where(remote => remote.CloneUrl == cloneUrl || remote.ConnectionId == connection);
        }

        IQueryable<Guid> identities = sharing.Select(remote => remote.RepositoryId);
        RepositoryRow[] rows = CancellableRows.Read(db.Repositories.Where(row => identities.Contains(row.RepositoryId))
            .OrderBy(row => row.RepositoryId).Include(row => row.Remotes), cancellationToken).ToArray();
        var held = CancellableRows.Read(db.WorkspaceRepositories
            .Where(checkout => identities.Contains(checkout.RepositoryId))
            .Select(checkout => new HeldCheckout(checkout.RepositoryId, checkout.WorkspaceId, checkout.CheckoutName, checkout.CheckoutPath)),
            cancellationToken).ToDictionary(checkout => checkout.RepositoryId);
        return Rebuilt(() => rows.Select(row =>
        {
            bool known = _repositories.ContainsKey(row.RepositoryId);
            GitRepository repository = Repository(row);
            if (!known && held.TryGetValue(row.RepositoryId, out HeldCheckout? checkout))
            {
                repository.RestoreAssignment(checkout.WorkspaceId, checkout.CheckoutName, CheckoutPlacement.Restore(checkout.CheckoutPath));
            }

            return repository;
        }).ToArray());
    }

    /// <inheritdoc/>
    /// <remarks>Only an endpoint that the workspace is linked to counts, so another workspace's endpoint is no endpoint here.</remarks>
    public ProviderConnection? FindConnection(Guid workspaceId, Guid connectionId)
    {
        if (!access.Allows(workspaceId))
        {
            return null;
        }

        Guid organization = WorkspaceCatalogScope.OrganizationId;
        ProviderConnectionRow? row = ProviderConnectionStore.LinkedTo(db, workspaceId).SingleOrDefault(connection =>
            connection.ConnectionId == connectionId && connection.OrganizationId == organization);
        return row is null
            ? null
            : Rebuilt(() => new ProviderConnection(row.ConnectionId, row.OrganizationId, row.Provider, new Uri(row.ServiceUrl)));
    }

    /// <inheritdoc/>
    /// <remarks>
    /// The repository row and its remote rows are staged only when neither this operation nor the database
    /// holds a repository with this identity. The assignment row takes its name, name key and path from
    /// the assignment as the aggregate holds it.
    /// </remarks>
    /// <exception cref="InvalidOperationException">
    /// The repository has no assignment, this operation did not load the workspace of the assignment, the
    /// assignment is stored already, or this operation removed the assignment of the repository: the row
    /// is keyed by the repository, so one operation cannot remove it and store it again.
    /// </exception>
    public void AddAssignment(GitRepository repository)
    {
        ArgumentNullException.ThrowIfNull(repository);
        WorkspaceRepository assignment = repository.Assignment
            ?? throw new InvalidOperationException("The repository has no assignment to store.");
        Loaded(assignment.WorkspaceId);
        if (_assignmentRows.ContainsKey(repository.Id))
        {
            throw new InvalidOperationException("The assignment of this repository is stored already.");
        }

        if (_released.Contains(repository.Id))
        {
            throw new InvalidOperationException("This operation removed the assignment of this repository and cannot store it again.");
        }

        if (!_repositoryRows.ContainsKey(repository.Id) && !db.Repositories.Any(row => row.RepositoryId == repository.Id))
        {
            var added = new RepositoryRow
            {
                RepositoryId = repository.Id,
                OrganizationId = repository.OrganizationId,
                Origin = repository.Origin,
                ShortName = repository.ShortName,
                Remotes = repository.Remotes.Select((remote, ordinal) => ToRow(repository, remote, ordinal)).ToList()
            };
            db.Repositories.Add(added);
            _repositoryRows.Add(repository.Id, added);
            _repositories[repository.Id] = repository;
        }

        var checkout = new WorkspaceRepositoryRow
        {
            RepositoryId = repository.Id,
            WorkspaceId = assignment.WorkspaceId,
            OrganizationId = repository.OrganizationId,
            CheckoutName = assignment.CheckoutName,
            CheckoutNameKey = assignment.CheckoutNameKey,
            CheckoutPath = assignment.Placement.ExternalPath
        };
        new WorkspaceStore(db).AddCheckout(checkout);
        _assignmentRows.Add(repository.Id, checkout);
    }

    /// <inheritdoc/>
    /// <exception cref="InvalidOperationException">This operation did not load the assignment.</exception>
    public void SavePlacement(WorkspaceRepository assignment)
    {
        ArgumentNullException.ThrowIfNull(assignment);
        AssignmentRow(assignment).CheckoutPath = assignment.Placement.ExternalPath;
    }

    /// <inheritdoc/>
    /// <remarks>Reviews and Designer own the records that outlive the assignment, so only its own row is removed.</remarks>
    /// <exception cref="InvalidOperationException">This operation did not load the assignment.</exception>
    public void RemoveAssignment(WorkspaceRepository assignment)
    {
        ArgumentNullException.ThrowIfNull(assignment);
        db.WorkspaceRepositories.Remove(AssignmentRow(assignment));
        _assignmentRows.Remove(assignment.RepositoryId);
        _released.Add(assignment.RepositoryId);
    }

    /// <inheritdoc/>
    /// <remarks>
    /// The aggregate keeps a retained remote in its position, so a row and its remote share an index. A
    /// row takes the address, locator and identity of its remote. A remote past the retained rows is
    /// appended after the highest retained ordinal.
    /// </remarks>
    /// <exception cref="InvalidOperationException">
    /// This operation did not hand out the repository, or a retained remote would move to another connection.
    /// </exception>
    public void SaveRemotes(GitRepository repository)
    {
        ArgumentNullException.ThrowIfNull(repository);
        if (!_repositoryRows.TryGetValue(repository.Id, out RepositoryRow? row)
            || !_repositories.TryGetValue(repository.Id, out GitRepository? known) || !ReferenceEquals(known, repository))
        {
            throw new InvalidOperationException(NotLoaded);
        }

        RepositoryRemoteRow[] retained = row.Remotes.OrderBy(remote => remote.Ordinal).ToArray();
        for (int index = 0; index < repository.Remotes.Count; index++)
        {
            RepositoryRemote remote = repository.Remotes[index];
            if (index >= retained.Length)
            {
                int ordinal = retained.Length == 0 ? index : checked(retained[^1].Ordinal + 1 + index - retained.Length);
                row.Remotes.Add(ToRow(repository, remote, ordinal));
                continue;
            }

            if (retained[index].ConnectionId != remote.HostedTarget?.ConnectionId)
            {
                throw new InvalidOperationException("A retained remote cannot move to another provider connection.");
            }

            retained[index].CloneUrl = remote.CloneUrl.AbsoluteUri;
            retained[index].RepositoryLocator = remote.HostedTarget?.RepositoryLocator;
            retained[index].ProviderIdentity = WriteIdentity(remote);
        }
    }

    // Rebuilds a repository once per operation. The rows of its remotes must be loaded.
    private GitRepository Repository(RepositoryRow row)
    {
        if (_repositories.TryGetValue(row.RepositoryId, out GitRepository? known))
        {
            return known;
        }

        var repository = new GitRepository(row.RepositoryId, row.OrganizationId, row.Origin, row.ShortName);
        foreach (RepositoryRemoteRow remote in row.Remotes.OrderBy(remote => remote.Ordinal))
        {
            var cloneUrl = new Uri(remote.CloneUrl);
            if (remote.ConnectionId is not { } connection)
            {
                repository.RestoreRemote(cloneUrl);
                continue;
            }

            string locator = remote.RepositoryLocator
                ?? throw new InvalidDataException("A stored repository remote names a provider endpoint without a locator.");
            if (StoredProviderIdentity.Read(remote.ProviderIdentity) is { } identity)
            {
                repository.RestoreRemote(cloneUrl, connection, locator, new(identity.Provider, identity.Organization, identity.NativeRepositoryId));
            }
            else
            {
                repository.RestoreUnresolvedRemote(cloneUrl, connection, locator);
            }
        }

        _repositories.Add(row.RepositoryId, repository);
        _repositoryRows[row.RepositoryId] = row;
        return repository;
    }

    private WorkspaceCheckouts Loaded(Guid workspaceId) => _workspaces.TryGetValue(workspaceId, out WorkspaceCheckouts? loaded)
        ? loaded
        : throw new InvalidOperationException(NotLoaded);

    private WorkspaceRepositoryRow AssignmentRow(WorkspaceRepository assignment) =>
        _assignmentRows.TryGetValue(assignment.RepositoryId, out WorkspaceRepositoryRow? row) && row.WorkspaceId == assignment.WorkspaceId
            ? row
            : throw new InvalidOperationException(NotLoaded);

    private static RepositoryRemoteRow ToRow(GitRepository repository, RepositoryRemote remote, int ordinal) => new()
    {
        RepositoryId = repository.Id,
        OrganizationId = repository.OrganizationId,
        Ordinal = ordinal,
        CloneUrl = remote.CloneUrl.AbsoluteUri,
        ConnectionId = remote.HostedTarget?.ConnectionId,
        RepositoryLocator = remote.HostedTarget?.RepositoryLocator,
        ProviderIdentity = WriteIdentity(remote)
    };

    // A remote that was retained without a resolved identity stays without one.
    private static string? WriteIdentity(RepositoryRemote remote) => remote.HostedTarget?.Identity is { } identity
        ? StoredProviderIdentity.Write(new(identity.Provider, identity.Organization, identity.NativeRepositoryId))
        : null;

    // An aggregate refuses a retained value with an argument error, which names a corrupt row here, not a caller's mistake.
    private static T Rebuilt<T>(Func<T> rebuild)
    {
        try
        {
            return rebuild();
        }
        catch (Exception error) when (error is ArgumentException or UriFormatException)
        {
            throw new InvalidDataException("A retained Workspace workspace, repository or endpoint is invalid.", error);
        }
    }

    private sealed record HeldCheckout(Guid RepositoryId, Guid WorkspaceId, string CheckoutName, string? CheckoutPath);
}
