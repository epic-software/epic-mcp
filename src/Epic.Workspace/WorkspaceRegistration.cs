using System.Collections.Concurrent;
using Epic.Workspace.Contracts;
using Epic.Workspace.Domain;
using WorkspaceAggregate = Epic.Workspace.Domain.Workspace;

namespace Epic.Workspace;

/// <summary>
/// Turns a setup draft and existing checkout folders into a local workspace.
/// </summary>
public sealed class WorkspaceRegistration(IWorkspaceRegistrationStorageService store, IRepositoryFolders folders, TimeProvider? clock = null)
{
    private static readonly TimeSpan s_draftLifetime = TimeSpan.FromMinutes(30);
    private readonly ConcurrentDictionary<Guid, DateTimeOffset> _drafts = new();
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    /// <summary>
    /// Scopes setup and repository reviews to the same installation catalog.
    /// </summary>
    internal static readonly Guid LocalOrganizationId = WorkspaceCatalogScope.OrganizationId;

    /// <summary>
    /// Gives each setup view a stable identity for launch retries.
    /// </summary>
    /// <param name="create">True to issue a fresh setup draft even when workspaces already exist.</param>
    /// <param name="cancellationToken">Cancels the catalog read before an entry is returned.</param>
    /// <returns>A setup entry with a new draft ID, or a resume entry without a draft ID. Reuse the returned ID for launch retries.</returns>
    public WorkspaceEntry Entry(bool create = false, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        bool canCreate = store.CanCreateWorkspace;
        if (create && !canCreate)
        {
            throw new WorkspaceSetupException("This Epic host is limited to selected workspaces and cannot create another one.");
        }

        RegisteredWorkspace[] workspaces = Catalog(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        var firstWorkspace = workspaces.Length == 0;
        RegisteredWorkspace? workspace = create ? WorkspaceCatalogScope.ImplicitWorkspace(workspaces) : null;
        return canCreate && (create || firstWorkspace)
            ? new("setup", firstWorkspace, IssueDraft(), workspace, workspaces)
            : new("workspace", false, null, workspace, workspaces);
    }

    /// <summary>
    /// Lists registered workspace identities and their review destinations.
    /// </summary>
    /// <param name="cancellationToken">Cancels the catalog read.</param>
    public RegisteredWorkspace[] Catalog(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return store.List(LocalOrganizationId, cancellationToken);
    }

    /// <summary>
    /// Delegates platform folder navigation through the filesystem port.
    /// </summary>
    public RepositoryFolderListing BrowseFolders(string? path, CancellationToken cancellationToken) => folders.Read(path, cancellationToken);

    /// <summary>
    /// Validates all folders before the catalog commits any registration.
    /// </summary>
    /// <param name="draftId">The nonempty setup identity returned by <see cref="Entry"/>. Keep it unchanged for identical retries.</param>
    /// <param name="name">The workspace display name, validated and trimmed by the domain.</param>
    /// <param name="repositories">A non-null array without null entries; empty creates a workspace without repositories.</param>
    /// <param name="cancellationToken">Cancels folder admission and storage before commit.</param>
    /// <returns>The authoritative catalog result, including persisted repository IDs on a replay.</returns>
    /// <exception cref="WorkspaceSetupException">Metadata or folders are invalid, or the draft identity was already used for a different registration.</exception>
    /// <exception cref="OperationCanceledException">Cancellation is requested.</exception>
    /// <remarks>New registrations require existing directories. Replays compare the normalized request with the retained checkout identities.</remarks>
    public RegisteredWorkspace Launch(Guid draftId, string name, WorkspaceRepositoryInput[] repositories, CancellationToken cancellationToken)
    {
        WorkspaceAggregate workspace;
        var checkouts = new Dictionary<Guid, (string Path, string? ShortName)>();
        try
        {
            workspace = new(draftId, LocalOrganizationId, draftId.ToString("N")[..20], name);
            var uniqueFolders = new HashSet<string>(folders.PathComparer);
            foreach (WorkspaceRepositoryInput input in repositories)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var path = folders.NormalizeFolderPath(input.Path);
                if (!uniqueFolders.Add(path))
                {
                    throw new WorkspaceSetupException("Each repository folder can only be added once.");
                }

                if (string.IsNullOrWhiteSpace(input.Name))
                {
                    throw new WorkspaceSetupException("A repository name is required.");
                }

                if (string.IsNullOrWhiteSpace(input.ShortKey))
                {
                    throw new WorkspaceSetupException("A repository short key is required.");
                }

                GitRepository repository = workspace.CreateRepository(input.Name.Trim(), shortName: input.ShortKey.Trim());
                checkouts.Add(repository.Id, (path, repository.ShortName));
            }
        }
        catch (WorkspaceRuleException error)
        {
            throw new WorkspaceSetupException(error.Message);
        }
        catch (InvalidOperationException error)
        {
            throw new WorkspaceSetupException(error.Message);
        }

        bool retained = false;
        try
        {
            foreach (string path in checkouts.Values.Select(checkout => checkout.Path))
            {
                cancellationToken.ThrowIfCancellationRequested();
                folders.NormalizeExistingFolder(path);
            }
        }
        catch (WorkspaceSetupException)
        {
            // A missing checkout can prevent a new launch while an exact prior registration remains recoverable.
            if (!store.MatchesRegistration(workspace, checkouts, cancellationToken))
            {
                throw;
            }

            retained = true;
        }

        if (!retained)
        {
            AdmitLaunch(workspace, checkouts, cancellationToken);
        }
        // A successful retry may have built new in-memory IDs. Only the catalog owns the persisted IDs.
        try
        {
            return Catalog(CancellationToken.None).SingleOrDefault(item => item.Id == workspace.Id)
                ?? throw new WorkspaceStorageException(outcomeUnknown: true);
        }
        catch (WorkspaceStorageException error) when (!error.OutcomeUnknown)
        {
            // Registration succeeded. A failed result read must keep recovery tied to the same draft.
            throw new WorkspaceStorageException(outcomeUnknown: true, error);
        }
    }

    private Guid IssueDraft()
    {
        DateTimeOffset now = _clock.GetUtcNow();
        foreach (KeyValuePair<Guid, DateTimeOffset> expired in _drafts.Where(item => item.Value <= now))
        {
            _drafts.TryRemove(expired);
        }

        var id = Guid.NewGuid();
        _drafts[id] = now + s_draftLifetime;
        return id;
    }

    private void AdmitLaunch(WorkspaceAggregate workspace, IReadOnlyDictionary<Guid, (string Path, string? ShortName)> checkouts,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!_drafts.TryRemove(workspace.Id, out DateTimeOffset expiry) || expiry <= _clock.GetUtcNow())
        {
            // A replay can read an existing registration. It can never create one after a deletion.
            if (!store.MatchesRegistration(workspace, checkouts, cancellationToken))
            {
                throw NewSetupRequired();
            }
            return;
        }

        try
        {
            if (!store.TryRegister(workspace, checkouts, cancellationToken))
            {
                throw NewSetupRequired();
            }
        }
        catch (Exception error) when (error is WorkspaceStorageException { OutcomeUnknown: false } or OperationCanceledException)
        {
            _drafts.TryAdd(workspace.Id, expiry);
            throw;
        }
    }

    private static WorkspaceSetupException NewSetupRequired() =>
        new("This setup expired or was already used. Open a new setup to create a workspace.", draftUnavailable: true);
}

/// <summary>
/// Tells the view whether to show setup or open the existing workspace.
/// </summary>
public sealed record WorkspaceEntry(string Mode, bool FirstWorkspace, Guid? DraftId, RegisteredWorkspace? Workspace, RegisteredWorkspace[] Workspaces);

/// <summary>
/// Keeps user-chosen repository labels independent of the selected folder path.
/// </summary>
public sealed record WorkspaceRepositoryInput(string Path, string Name, string ShortKey);

/// <summary>
/// Keeps the navigation and review destinations tied to their registered workspace.
/// </summary>
public sealed record RegisteredWorkspace(Guid Id, string Code, string Name, RegisteredRepository[] Repositories);

/// <summary>
/// Identifies a registered checkout without contacting its provider.
/// </summary>
public sealed record RegisteredRepository(Guid Id, string Name, string ShortKey);
