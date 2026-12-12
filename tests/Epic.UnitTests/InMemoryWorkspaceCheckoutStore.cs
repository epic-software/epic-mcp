using Epic.Workspace;
using Epic.Workspace.Contracts;
using Epic.Workspace.Domain;
using WorkspaceAggregate = Epic.Workspace.Domain.Workspace;

namespace Epic.UnitTests;

/// <summary>
/// Holds workspaces, assignments, repositories, connection links and checkout operations as plain rows, and rebuilds fresh
/// aggregates for every operation, as a database adapter of <see cref="IWorkspaceCheckoutStore"/> does.
/// </summary>
/// <remarks>
/// A write works on a staged copy of the rows and swaps it in only when the use case returns normally,
/// so a use case that throws stores nothing, whatever it did to the aggregates. One lock serializes every
/// operation, seed and inspection. Writer methods throw <see cref="InvalidOperationException"/> for an
/// aggregate that storage does not hold, because that is a bug in the caller, not a storage failure.
/// </remarks>
internal sealed class InMemoryWorkspaceCheckoutStore : IWorkspaceCheckoutStore
{
    private readonly Lock _gate = new();
    private Rows _committed = new();
    private Exception? _nextReadFailure;
    private Exception? _nextWriteFailure;
    private WriteFailure _nextWriteFailureMode;

    /// <summary>
    /// Selects when an injected write failure is thrown.
    /// </summary>
    internal enum WriteFailure
    {
        /// <summary>
        /// Throws before the use case runs; nothing is stored.
        /// </summary>
        BeforeWrite,

        /// <summary>
        /// Runs the use case, discards what it saved and throws; nothing is stored.
        /// </summary>
        DiscardChanges,

        /// <summary>
        /// Runs the use case, commits what it saved and then throws, as a lost commit acknowledgement does.
        /// </summary>
        AfterCommit,
    }

    /// <summary>
    /// The host's workspace limit that the reader applies. Unrestricted by default.
    /// </summary>
    internal WorkspaceAccess Access
    {
        get
        {
            lock (_gate)
            {
                return field;
            }
        }
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            lock (_gate)
            {
                field = value;
            }
        }
    } = WorkspaceAccess.Unrestricted;

    /// <summary>
    /// Counts the writes that committed, including one that committed before an injected failure.
    /// </summary>
    internal int CommittedWrites
    {
        get
        {
            lock (_gate)
            {
                return field;
            }
        }
        private set;
    }

    /// <summary>
    /// Creates the failure a storage adapter reports when a write failed before commit.
    /// </summary>
    /// <returns>A failure with a known outcome.</returns>
    internal static WorkspaceStorageException Unavailable() => new(outcomeUnknown: false);

    /// <summary>
    /// Creates the failure a storage adapter reports when a commit could not be confirmed.
    /// </summary>
    /// <returns>A failure with an unknown outcome.</returns>
    internal static WorkspaceStorageException OutcomeUnknown() => new(outcomeUnknown: true);

    /// <summary>
    /// Creates the failure a storage adapter reports when a snapshot read failed.
    /// </summary>
    /// <returns>A read failure.</returns>
    internal static WorkspaceStorageException ReadUnavailable() => new(outcomeUnknown: false, readFailure: true);

    /// <summary>
    /// Opens a handle that shares committed rows but keeps its own workspace limit.
    /// </summary>
    internal IWorkspaceCheckoutStore WithAccess(WorkspaceAccess access)
    {
        ArgumentNullException.ThrowIfNull(access);
        return new ScopedStore(this, access);
    }

    /// <inheritdoc />
    public T Read<T>(Func<IWorkspaceCheckoutReader, T> read, CancellationToken cancellationToken) =>
        Read(read, access: null, cancellationToken);

    private T Read<T>(Func<IWorkspaceCheckoutReader, T> read, WorkspaceAccess? access, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(read);
        lock (_gate)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_nextReadFailure is { } failure)
            {
                _nextReadFailure = null;
                throw failure;
            }

            var session = new Session(_committed, access ?? Access, writable: false);
            try
            {
                return read(session);
            }
            finally
            {
                session.Close();
            }
        }
    }

    /// <inheritdoc />
    public T Write<T>(Func<IWorkspaceCheckoutWriter, T> write, CancellationToken cancellationToken) =>
        Write(write, access: null, cancellationToken);

    private T Write<T>(Func<IWorkspaceCheckoutWriter, T> write, WorkspaceAccess? access, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(write);
        lock (_gate)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Exception? failure = _nextWriteFailure;
            WriteFailure mode = _nextWriteFailureMode;
            _nextWriteFailure = null;
            if (failure is not null && mode == WriteFailure.BeforeWrite)
            {
                throw failure;
            }

            Rows staged = _committed.Copy();
            var session = new Session(staged, access ?? Access, writable: true);
            T result;
            try
            {
                result = write(session);
            }
            finally
            {
                session.Close();
            }

            cancellationToken.ThrowIfCancellationRequested();
            if (failure is not null && mode == WriteFailure.DiscardChanges)
            {
                throw failure;
            }

            // The database checks its unique checkout name key per workspace at commit and reports a storage failure.
            if (staged.Operations.Values.GroupBy(static row => (row.WorkspaceId, Key: CheckoutOperation.NameKey(row.CheckoutName)))
                .Any(static group => group.Count() > 1))
            {
                throw Unavailable();
            }

            _committed = staged;
            CommittedWrites++;
            if (failure is not null)
            {
                throw failure;
            }

            return result;
        }
    }

    private sealed class ScopedStore(InMemoryWorkspaceCheckoutStore store, WorkspaceAccess access) : IWorkspaceCheckoutStore
    {
        /// <inheritdoc />
        public T Read<T>(Func<IWorkspaceCheckoutReader, T> read, CancellationToken cancellationToken) =>
            store.Read(read, access, cancellationToken);

        /// <inheritdoc />
        public T Write<T>(Func<IWorkspaceCheckoutWriter, T> write, CancellationToken cancellationToken) =>
            store.Write(write, access, cancellationToken);
    }

    /// <summary>
    /// Makes the next write throw the given exception at the given moment.
    /// </summary>
    /// <param name="exception">The exception to throw, typically a <see cref="WorkspaceStorageException"/>.</param>
    /// <param name="mode">When the exception is thrown.</param>
    internal void FailNextWrite(Exception exception, WriteFailure mode)
    {
        ArgumentNullException.ThrowIfNull(exception);
        lock (_gate)
        {
            _nextWriteFailure = exception;
            _nextWriteFailureMode = mode;
        }
    }

    /// <summary>
    /// Makes the next read throw the given exception before the use case runs.
    /// </summary>
    /// <param name="exception">The exception to throw, typically a <see cref="WorkspaceStorageException"/>.</param>
    internal void FailNextRead(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        lock (_gate)
        {
            _nextReadFailure = exception;
        }
    }

    /// <summary>
    /// Stores a workspace without assignments.
    /// </summary>
    /// <param name="id">The workspace identity.</param>
    /// <param name="organizationId">The owning organization.</param>
    /// <param name="code">The URL code, as <see cref="WorkspaceAggregate"/> admits it.</param>
    /// <param name="name">The display name.</param>
    /// <param name="folder">The stored folder text, not judged, or null when none is chosen.</param>
    internal void AddWorkspace(Guid id, Guid organizationId, string code, string name, string? folder = null)
    {
        lock (_gate)
        {
            if (!_committed.Workspaces.TryAdd(id, new WorkspaceRow(id, organizationId, code, name, folder)))
            {
                throw new InvalidOperationException("This workspace is stored already.");
            }
        }
    }

    /// <summary>
    /// Stores a copy of a repository with its remotes, and optionally its assignment to a stored workspace.
    /// </summary>
    /// <param name="repository">The repository whose state is copied. Its own assignment is ignored.</param>
    /// <param name="workspaceId">The workspace that holds the repository, or null for a retained unassigned repository.</param>
    /// <param name="checkoutName">The stored checkout name, required with a workspace.</param>
    /// <param name="storedPath">The stored external path, or null for a managed checkout.</param>
    /// <param name="ownerWorkspaceId">The retained owner when the fixture has no active checkout.</param>
    internal void AddRepository(GitRepository repository, Guid? workspaceId = null, string? checkoutName = null, string? storedPath = null,
        Guid? ownerWorkspaceId = null)
    {
        ArgumentNullException.ThrowIfNull(repository);
        lock (_gate)
        {
            if (_committed.Repositories.ContainsKey(repository.Id))
            {
                throw new InvalidOperationException("This repository is stored already.");
            }

            if (workspaceId is { } holder)
            {
                ArgumentNullException.ThrowIfNull(checkoutName);
                _committed.RequireWorkspace(holder);
            }

            _committed.Repositories.Add(repository.Id,
                RepositoryRow.From(repository) with { OwnerWorkspaceId = repository.OwnerWorkspaceId ?? workspaceId ?? ownerWorkspaceId });
            if (workspaceId is { } assigned)
            {
                _committed.Assignments.Add(new AssignmentRow(assigned, repository.Id, checkoutName!, storedPath));
            }
        }
    }

    /// <summary>
    /// Records that a stored workspace uses a provider connection.
    /// </summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="connection">The connection, whose state is copied.</param>
    internal void LinkConnection(Guid workspaceId, ProviderConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        lock (_gate)
        {
            _committed.RequireWorkspace(workspaceId);
            _committed.Connections.RemoveAll(link => link.WorkspaceId == workspaceId && link.Id == connection.Id);
            _committed.Connections.Add(new ConnectionRow(workspaceId, connection.Id, connection.OrganizationId, connection.Provider, connection.ServiceUrl));
        }
    }

    /// <summary>
    /// Replaces the stored folder text of a workspace without judging it.
    /// </summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="folder">The text to store, also one that no longer passes the folder rule, or null.</param>
    internal void SetStoredFolder(Guid workspaceId, string? folder)
    {
        lock (_gate)
        {
            _committed.Workspaces[workspaceId] = _committed.RequireWorkspace(workspaceId) with { Folder = folder };
        }
    }

    /// <summary>
    /// Reads the stored folder text of a workspace.
    /// </summary>
    /// <param name="workspaceId">A stored workspace.</param>
    /// <returns>The folder exactly as stored, or null when none is.</returns>
    internal string? StoredFolder(Guid workspaceId)
    {
        lock (_gate)
        {
            return _committed.RequireWorkspace(workspaceId).Folder;
        }
    }

    /// <summary>
    /// Lists the stored assignments of a workspace, ordered by checkout name and then by repository.
    /// </summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <returns>The stored assignments; empty for an unknown workspace.</returns>
    internal IReadOnlyList<StoredAssignment> StoredAssignments(Guid workspaceId)
    {
        lock (_gate)
        {
            return [.. _committed.AssignmentsOf(workspaceId).Select(static row => new StoredAssignment(row.RepositoryId, row.CheckoutName, row.StoredPath))];
        }
    }

    /// <summary>
    /// Tells whether a repository is stored, assigned or not.
    /// </summary>
    /// <param name="repositoryId">The repository.</param>
    /// <returns>True when the repository is stored.</returns>
    internal bool HasRepository(Guid repositoryId)
    {
        lock (_gate)
        {
            return _committed.Repositories.ContainsKey(repositoryId);
        }
    }

    /// <summary>
    /// Lists the stored remotes of a repository in their stored order.
    /// </summary>
    /// <param name="repositoryId">A stored repository.</param>
    /// <returns>The stored remotes.</returns>
    internal IReadOnlyList<StoredRemote> StoredRemotes(Guid repositoryId)
    {
        lock (_gate)
        {
            return _committed.Repositories.TryGetValue(repositoryId, out RepositoryRow? row)
                ? row.Remotes
                : throw new InvalidOperationException("This repository is not stored.");
        }
    }

    /// <summary>
    /// Stores a copy of a checkout operation as another host would have left it, replacing any stored
    /// operation with the same identity or the same checkout name key in its workspace.
    /// </summary>
    /// <param name="operation">The operation whose state is copied. Its workspace must be stored.</param>
    internal void AddOperation(CheckoutOperation operation)
    {
        ArgumentNullException.ThrowIfNull(operation);
        lock (_gate)
        {
            _committed.RequireWorkspace(operation.WorkspaceId);
            string key = operation.CheckoutNameKey;
            foreach (OperationRow held in _committed.Operations.Values.Where(row => row.WorkspaceId == operation.WorkspaceId
                && CheckoutOperation.NameKey(row.CheckoutName) == key).ToArray())
            {
                _committed.Operations.Remove(held.Id);
            }

            _committed.Operations[operation.Id] = OperationRow.From(operation);
        }
    }

    /// <summary>
    /// Rebuilds the stored checkout operations of a workspace, whatever the host's workspace limit.
    /// </summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <returns>New instances in checkout name key order; empty for an unknown workspace.</returns>
    internal IReadOnlyList<CheckoutOperation> StoredOperations(Guid workspaceId)
    {
        lock (_gate)
        {
            return [.. _committed.OperationsOf(workspaceId).Select(static row => row.Restore())];
        }
    }

    /// <summary>
    /// Holds one stored assignment as a test reads it.
    /// </summary>
    /// <param name="RepositoryId">The assigned repository.</param>
    /// <param name="CheckoutName">The stored checkout name.</param>
    /// <param name="StoredPath">The stored external path, or null for a managed checkout.</param>
    internal sealed record StoredAssignment(Guid RepositoryId, string CheckoutName, string? StoredPath);

    /// <summary>
    /// Holds one stored remote.
    /// </summary>
    /// <param name="CloneUrl">The clone address.</param>
    /// <param name="ConnectionId">The connection of a hosted remote, or null for a clone-only remote.</param>
    /// <param name="RepositoryLocator">The locator of a hosted remote, or null for a clone-only remote.</param>
    /// <param name="Identity">The provider identity of a hosted remote, or null when it is clone-only or unresolved.</param>
    internal sealed record StoredRemote(Uri CloneUrl, Guid? ConnectionId, string? RepositoryLocator, RepositoryIdentity? Identity)
    {
        /// <summary>
        /// Copies the state of a remote.
        /// </summary>
        /// <param name="remote">The remote.</param>
        /// <returns>The stored row.</returns>
        internal static StoredRemote From(RepositoryRemote remote) => new(remote.CloneUrl, remote.HostedTarget?.ConnectionId,
            remote.HostedTarget?.RepositoryLocator, remote.HostedTarget?.Identity);
    }

    /// <summary>
    /// Holds one stored workspace.
    /// </summary>
    private sealed record WorkspaceRow(Guid Id, Guid OrganizationId, string Code, string Name, string? Folder);

    /// <summary>
    /// Holds one stored assignment of a repository to a workspace.
    /// </summary>
    private sealed record AssignmentRow(Guid WorkspaceId, Guid RepositoryId, string CheckoutName, string? StoredPath);

    /// <summary>
    /// Holds one stored repository with its remotes in stored order.
    /// </summary>
    private sealed record RepositoryRow(Guid Id, Guid OrganizationId, Guid? OwnerWorkspaceId, RepositoryOrigin Origin, string? ShortName, StoredRemote[] Remotes)
    {
        /// <summary>
        /// Copies the state of a repository, without its assignment.
        /// </summary>
        internal static RepositoryRow From(GitRepository repository) => new(repository.Id, repository.OrganizationId, repository.OwnerWorkspaceId, repository.Origin,
            repository.ShortName, [.. repository.Remotes.Select(StoredRemote.From)]);
    }

    /// <summary>
    /// Holds one provider connection that a workspace uses.
    /// </summary>
    private sealed record ConnectionRow(Guid WorkspaceId, Guid Id, Guid OrganizationId, RemoteProvider Provider, Uri ServiceUrl);

    /// <summary>
    /// Holds one stored checkout operation.
    /// </summary>
    private sealed record OperationRow(Guid Id, Guid WorkspaceId, string CheckoutName, CheckoutOperationKind Kind, string? Subject,
        Guid HostId, DateTimeOffset Heartbeat, string? Failure, string? Folder, string? LayoutIdentity)
    {
        /// <summary>
        /// Copies the state an operation has now.
        /// </summary>
        internal static OperationRow From(CheckoutOperation operation) => new(operation.Id, operation.WorkspaceId, operation.CheckoutName,
            operation.Kind, operation.Subject, operation.HostId, operation.Heartbeat, operation.Failure, operation.Folder, operation.LayoutIdentity);

        /// <summary>
        /// Rebuilds a new instance of the stored operation.
        /// </summary>
        internal CheckoutOperation Restore() => CheckoutOperation.Restore(Id, WorkspaceId, CheckoutName, Kind, Subject, HostId, Heartbeat, Failure, Folder, LayoutIdentity);
    }

    /// <summary>
    /// Holds every stored row. Rows are immutable, so a copy only copies the collections.
    /// </summary>
    private sealed class Rows
    {
        internal Dictionary<Guid, WorkspaceRow> Workspaces { get; private init; } = [];

        internal Dictionary<Guid, RepositoryRow> Repositories { get; private init; } = [];

        internal List<AssignmentRow> Assignments { get; private init; } = [];

        internal List<ConnectionRow> Connections { get; private init; } = [];

        internal Dictionary<Guid, OperationRow> Operations { get; private init; } = [];

        internal Dictionary<Guid, CheckoutDeletionIntent> Deletions { get; private init; } = [];
        internal Dictionary<Guid, CheckoutLinkIntent> Links { get; private init; } = [];

        /// <summary>
        /// Copies the collections, so changes to the copy leave these rows as they are.
        /// </summary>
        internal Rows Copy() => new()
        {
            Workspaces = new(Workspaces),
            Repositories = new(Repositories),
            Assignments = [.. Assignments],
            Connections = [.. Connections],
            Operations = new(Operations),
            Deletions = new(Deletions),
            Links = new(Links),
        };

        /// <summary>
        /// Lists the checkout operations of a workspace, ordered by checkout name key.
        /// </summary>
        internal IEnumerable<OperationRow> OperationsOf(Guid workspaceId) => Operations.Values
            .Where(row => row.WorkspaceId == workspaceId)
            .OrderBy(static row => CheckoutOperation.NameKey(row.CheckoutName), StringComparer.Ordinal)
            .ThenBy(static row => row.Id);

        /// <summary>
        /// Finds a stored workspace or fails as a caller bug.
        /// </summary>
        internal WorkspaceRow RequireWorkspace(Guid workspaceId) => Workspaces.TryGetValue(workspaceId, out WorkspaceRow? row)
            ? row
            : throw new InvalidOperationException("This workspace is not stored.");

        /// <summary>
        /// Lists the assignments of a workspace, ordered by checkout name and then by repository.
        /// </summary>
        internal IEnumerable<AssignmentRow> AssignmentsOf(Guid workspaceId) => Assignments
            .Where(row => row.WorkspaceId == workspaceId)
            .OrderBy(static row => row.CheckoutName, StringComparer.Ordinal)
            .ThenBy(static row => row.RepositoryId);
    }

    /// <summary>
    /// Serves one operation: rebuilds aggregates from the rows it was given, once per identity, and writes
    /// to those rows when it may.
    /// </summary>
    private sealed class Session(Rows rows, WorkspaceAccess access, bool writable) : IWorkspaceCheckoutWriter
    {
        private readonly Dictionary<Guid, GitRepository> _repositories = [];
        private readonly Dictionary<Guid, WorkspaceCheckouts> _workspaces = [];
        private readonly Dictionary<Guid, CheckoutOperation> _operations = [];
        private readonly HashSet<Guid> _listedOperations = [];
        private readonly HashSet<Guid> _removedOperations = [];
        private bool _closed;

        /// <summary>
        /// Ends the operation; the session refuses every later call.
        /// </summary>
        internal void Close() => _closed = true;

        /// <inheritdoc />
        public WorkspaceCheckouts? Find(Guid workspaceId)
        {
            RequireOpen();
            if (!access.Allows(workspaceId) || !rows.Workspaces.TryGetValue(workspaceId, out WorkspaceRow? row))
            {
                return null;
            }

            if (_workspaces.TryGetValue(workspaceId, out WorkspaceCheckouts? loaded))
            {
                return loaded;
            }

            var workspace = WorkspaceAggregate.Restore(row.Id, row.OrganizationId, row.Code, row.Name, row.Folder);
            List<GitRepository> repositories = [];
            foreach (AssignmentRow assignment in rows.AssignmentsOf(workspaceId))
            {
                GitRepository repository = Repository(assignment.RepositoryId);
                workspace.RestoreAssignment(repository, assignment.CheckoutName, CheckoutPlacement.Restore(assignment.StoredPath));
                repositories.Add(repository);
            }

            var checkouts = new WorkspaceCheckouts(workspace, repositories);
            _workspaces.Add(workspaceId, checkouts);
            return checkouts;
        }

        /// <inheritdoc />
        public GitRepository[] SharingRemote(GitRepository candidate)
        {
            ArgumentNullException.ThrowIfNull(candidate);
            RequireOpen();
            if (candidate.PrimaryRemote is not { } primary)
            {
                return [];
            }

            Guid? connectionId = primary.HostedTarget?.ConnectionId;
            string address = primary.CloneUrl.AbsoluteUri;
            List<GitRepository> sharing = [];
            foreach (RepositoryRow row in rows.Repositories.Values.OrderBy(static row => row.Id))
            {
                if (row.OrganizationId != candidate.OrganizationId || !row.Remotes.Any(remote =>
                    connectionId is not null && remote.ConnectionId == connectionId
                    || string.Equals(remote.CloneUrl.AbsoluteUri, address, StringComparison.Ordinal)))
                {
                    continue;
                }

                // A repository this operation handed out already carries what the use case made of its assignment.
                bool handedOut = _repositories.ContainsKey(row.Id);
                GitRepository repository = Repository(row.Id);
                if (!handedOut && rows.Assignments.Find(assignment => assignment.RepositoryId == row.Id) is { } held)
                {
                    repository.RestoreAssignment(held.WorkspaceId, held.CheckoutName, CheckoutPlacement.Restore(held.StoredPath));
                }

                sharing.Add(repository);
            }

            return [.. sharing];
        }

        /// <inheritdoc />
        public ProviderConnection? FindConnection(Guid workspaceId, Guid connectionId)
        {
            RequireOpen();
            if (!access.Allows(workspaceId) || !rows.Workspaces.ContainsKey(workspaceId))
            {
                return null;
            }

            return rows.Connections.Find(link => link.WorkspaceId == workspaceId && link.Id == connectionId) is { } row
                ? new ProviderConnection(row.Id, row.OrganizationId, row.Provider, row.ServiceUrl)
                : null;
        }

        /// <inheritdoc />
        public ProviderConnection RegisterConnection(WorkspaceProviderConnection endpoint)
        {
            RequireWritable();
            WorkspaceCheckouts current = Find(endpoint.WorkspaceId) ?? throw new InvalidOperationException("The workspace is unavailable.");
            RemoteProvider provider = endpoint.Provider == "GitHub" ? RemoteProvider.GitHub : RemoteProvider.AzureDevOps;
            var connection = new ProviderConnection(Guid.NewGuid(), current.Workspace.OrganizationId, provider, endpoint.ServiceUrl);
            rows.Connections.Add(new(endpoint.WorkspaceId, connection.Id, connection.OrganizationId, provider, endpoint.ServiceUrl));
            return connection;
        }

        /// <inheritdoc />
        public void AddAssignment(GitRepository repository)
        {
            ArgumentNullException.ThrowIfNull(repository);
            RequireWritable();
            WorkspaceRepository assignment = repository.Assignment
                ?? throw new InvalidOperationException("The repository has no assignment to store.");
            rows.RequireWorkspace(assignment.WorkspaceId);
            if (rows.Assignments.Exists(row => row.RepositoryId == repository.Id))
            {
                throw new InvalidOperationException("An assignment of this repository is stored already.");
            }

            rows.Repositories.TryAdd(repository.Id, RepositoryRow.From(repository));
            rows.Assignments.Add(new AssignmentRow(assignment.WorkspaceId, repository.Id, assignment.CheckoutName, assignment.Placement.ExternalPath));
        }

        /// <inheritdoc />
        public void SavePlacement(WorkspaceRepository assignment)
        {
            ArgumentNullException.ThrowIfNull(assignment);
            RequireWritable();
            int index = IndexOf(assignment);
            rows.Assignments[index] = rows.Assignments[index] with { StoredPath = assignment.Placement.ExternalPath };
        }

        /// <inheritdoc />
        public void RemoveAssignment(WorkspaceRepository assignment)
        {
            ArgumentNullException.ThrowIfNull(assignment);
            RequireWritable();
            rows.Assignments.RemoveAt(IndexOf(assignment));
        }

        /// <inheritdoc />
        public void SaveRemotes(GitRepository repository)
        {
            ArgumentNullException.ThrowIfNull(repository);
            RequireWritable();
            if (!rows.Repositories.TryGetValue(repository.Id, out RepositoryRow? row))
            {
                throw new InvalidOperationException("This repository is not stored.");
            }

            rows.Repositories[repository.Id] = row with { Remotes = [.. repository.Remotes.Select(StoredRemote.From)] };
        }

        /// <inheritdoc />
        /// <remarks>
        /// The rows of a workspace are rebuilt once per operation. Later calls return the same instances,
        /// without the ones this operation removed and with the ones it saved, again in checkout name key order.
        /// </remarks>
        public CheckoutDeletionIntent[] Deletions(Guid workspaceId) => access.Allows(workspaceId)
            ? [.. rows.Deletions.Values.Where(deletion => deletion.WorkspaceId == workspaceId)]
            : [];

        public void SaveDeletion(CheckoutDeletionIntent deletion) => rows.Deletions[deletion.Id] = deletion;

        public void RemoveDeletion(CheckoutDeletionIntent deletion) => rows.Deletions.Remove(deletion.Id);

        public CheckoutLinkIntent[] Links(Guid workspaceId) => access.Allows(workspaceId)
            ? [.. rows.Links.Values.Where(link => link.WorkspaceId == workspaceId)]
            : [];

        public void AddLink(CheckoutLinkIntent link)
        {
            if (!access.Allows(link.WorkspaceId) || rows.Links.Values.Any(other =>
                (other.WorkspaceId == link.WorkspaceId && CheckoutOperation.NameKey(other.CheckoutName) == CheckoutOperation.NameKey(link.CheckoutName))
                || (other.ConnectionId == link.ConnectionId && other.Identity.HasSameNativeId(link.Identity))))
            {
                throw new InvalidOperationException("The pending checkout name or source is already reserved.");
            }

            rows.Links.Add(link.Id, link);
        }

        public void RemoveLink(CheckoutLinkIntent link)
        {
            if (access.Allows(link.WorkspaceId))
            {
                rows.Links.Remove(link.Id);
            }
        }

        public CheckoutOperation[] Operations(Guid workspaceId)
        {
            RequireOpen();
            if (!access.Allows(workspaceId))
            {
                return [];
            }

            if (_listedOperations.Add(workspaceId))
            {
                foreach (OperationRow row in rows.OperationsOf(workspaceId))
                {
                    if (!_operations.ContainsKey(row.Id) && !_removedOperations.Contains(row.Id))
                    {
                        _operations.Add(row.Id, row.Restore());
                    }
                }
            }

            return [.. _operations.Values.Where(operation => operation.WorkspaceId == workspaceId)
                .OrderBy(static operation => operation.CheckoutNameKey, StringComparer.Ordinal)
                .ThenBy(static operation => operation.Id)];
        }

        /// <inheritdoc />
        /// <remarks>
        /// The row takes the state the operation has at this call. The unique checkout name key is checked
        /// at commit, so one write can remove the operation of a name and save a new one.
        /// </remarks>
        public void Save(CheckoutOperation operation)
        {
            ArgumentNullException.ThrowIfNull(operation);
            RequireWritable();
            if (_operations.TryGetValue(operation.Id, out CheckoutOperation? known))
            {
                if (!ReferenceEquals(known, operation))
                {
                    throw new InvalidOperationException("This operation did not hand out the checkout operation it was asked to store.");
                }

                rows.Operations[operation.Id] = OperationRow.From(operation);
                return;
            }

            if (_removedOperations.Contains(operation.Id))
            {
                throw new InvalidOperationException("This operation removed the checkout operation and cannot store it again.");
            }

            if (!access.Allows(operation.WorkspaceId))
            {
                throw new InvalidOperationException("The workspace of the checkout operation is outside the host's workspace limit.");
            }

            rows.RequireWorkspace(operation.WorkspaceId);
            if (rows.Operations.ContainsKey(operation.Id))
            {
                throw new InvalidOperationException("This checkout operation is stored already and was not handed out by this operation.");
            }

            rows.Operations.Add(operation.Id, OperationRow.From(operation));
            _operations.Add(operation.Id, operation);
        }

        /// <inheritdoc />
        public void Remove(CheckoutOperation operation)
        {
            ArgumentNullException.ThrowIfNull(operation);
            RequireWritable();
            if (!_operations.TryGetValue(operation.Id, out CheckoutOperation? known) || !ReferenceEquals(known, operation))
            {
                throw new InvalidOperationException("This operation did not hand out the checkout operation it was asked to remove.");
            }

            rows.Operations.Remove(operation.Id);
            _operations.Remove(operation.Id);
            _removedOperations.Add(operation.Id);
        }

        private int IndexOf(WorkspaceRepository assignment)
        {
            int index = rows.Assignments.FindIndex(row => row.WorkspaceId == assignment.WorkspaceId && row.RepositoryId == assignment.RepositoryId);
            return index >= 0 ? index : throw new InvalidOperationException("This assignment is not stored.");
        }

        private GitRepository Repository(Guid repositoryId)
        {
            if (_repositories.TryGetValue(repositoryId, out GitRepository? loaded))
            {
                return loaded;
            }

            RepositoryRow row = rows.Repositories[repositoryId];
            var repository = new GitRepository(row.Id, row.OrganizationId, row.Origin, row.ShortName, row.OwnerWorkspaceId);
            foreach (StoredRemote remote in row.Remotes)
            {
                if (remote.ConnectionId is { } connectionId && remote.Identity is null)
                {
                    repository.RestoreUnresolvedRemote(remote.CloneUrl, connectionId, remote.RepositoryLocator!);
                }
                else
                {
                    repository.RestoreRemote(remote.CloneUrl, remote.ConnectionId, remote.RepositoryLocator, remote.Identity);
                }
            }

            _repositories.Add(repositoryId, repository);
            return repository;
        }

        private void RequireOpen() => ObjectDisposedException.ThrowIf(_closed, this);

        private void RequireWritable()
        {
            RequireOpen();
            if (!writable)
            {
                throw new InvalidOperationException("A read cannot store anything.");
            }
        }
    }
}
