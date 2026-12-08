using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Sql.RowMappers;
using Epic.Workspace.Data.Sql.Rows;
using Epic.Workspace.Data.Sql.StoredFormats;
using Epic.Workspace.Data.Sql.Stores;
using Epic.Workspace.Domain;
using Microsoft.EntityFrameworkCore;

namespace Epic.Workspace.Data.Sql;

/// <summary>
/// Maintains managed checkout assignments without deleting their durable repository records.
/// </summary>
internal sealed class SqliteRepositoryLinkStorage(WorkspaceUnitOfWork work, WorkspaceAccess access) : IRepositoryLinkStorage
{
    private static readonly StringComparison s_pathComparison = OperatingSystem.IsWindows()
        ? StringComparison.OrdinalIgnoreCase
        : StringComparison.Ordinal;

    /// <summary>
    /// Reads the permitted workspace and all its retained checkout details in a single SQLite snapshot.
    /// </summary>
    public RepositoryLinkSnapshot? Read(Guid workspaceId, CancellationToken cancellationToken) =>
        access.Allows(workspaceId) ? work.Read(db => ReadSnapshot(db, workspaceId, cancellationToken), cancellationToken) : null;

    /// <summary>
    /// Checks a clone reservation in one authorized snapshot before the caller writes to disk.
    /// </summary>
    public RepositoryLinkStatus CheckLink(Guid workspaceId, WorkspaceLayout expectedLayout, string checkoutName, GitRepository candidate,
        CancellationToken cancellationToken) => access.Allows(workspaceId)
        ? work.Read(db => AssessLink(db, workspaceId, expectedLayout, checkoutName, candidate, cancellationToken).Status, cancellationToken)
        : RepositoryLinkStatus.Changed;

    /// <summary>
    /// Creates or reassigns the repository under the same writer lock that checks the name and the remote.
    /// </summary>
    public RepositoryLinkResult TryLink(Guid workspaceId, WorkspaceLayout expectedLayout, string checkoutName, GitRepository candidate,
        CancellationToken cancellationToken) => access.Allows(workspaceId)
        ? work.Write(db => Link(db, workspaceId, expectedLayout, checkoutName, candidate, cancellationToken), cancellationToken)
        : new(RepositoryLinkStatus.Changed);

    /// <summary>
    /// Switches an unchanged external assignment to its managed path without changing its repository identity.
    /// </summary>
    public bool TryAdopt(Guid workspaceId, WorkspaceLayout expectedLayout, ManagedRepositoryCheckout checkout, CancellationToken cancellationToken) =>
        access.Allows(workspaceId) && work.Write(db =>
        {
            WorkspaceRow? workspace = FindWorkspace(db, workspaceId);
            WorkspaceRepositoryRow? assignment = FindAssignment(db, workspaceId, checkout, workspace, expectedLayout.Folder);
            if (assignment?.CheckoutPath is null || !WorkspaceLayout.IsDirectoryName(assignment.CheckoutName))
            {
                return false;
            }

            assignment.CheckoutPath = null;
            return true;
        }, cancellationToken);

    /// <summary>
    /// Removes only the matching assignment so the repository identity and its remotes remain available for relinking.
    /// </summary>
    public bool TryRelease(Guid workspaceId, string? expectedFolder, ManagedRepositoryCheckout checkout, CancellationToken cancellationToken) =>
        access.Allows(workspaceId) && work.Write(db =>
        {
            WorkspaceRow? workspace = FindWorkspace(db, workspaceId);
            if (FindAssignment(db, workspaceId, checkout, workspace, expectedFolder) is not { } assignment)
            {
                return false;
            }

            // Reviews and Designer own the records that outlive the assignment.
            db.WorkspaceRepositories.Remove(assignment);
            return true;
        }, cancellationToken);

    private static RepositoryLinkSnapshot? ReadSnapshot(WorkspaceDbContext db, Guid workspaceId, CancellationToken cancellationToken)
    {
        if (FindWorkspace(db, workspaceId) is not { } workspace)
        {
            return null;
        }

        IQueryable<WorkspaceRepositoryRow> checkouts = db.WorkspaceRepositories
            .Where(row => row.WorkspaceId == workspaceId && row.OrganizationId == workspace.OrganizationId)
            .OrderBy(row => row.CheckoutName).ThenBy(row => row.RepositoryId)
            .Include(row => row.Repository!).ThenInclude(repository => repository.Remotes);
        ManagedRepositoryCheckout[] rows = CancellableRows.Read(checkouts, cancellationToken).Select(row =>
        {
            RepositoryRemoteRow[] remotes = row.Repository!.Remotes.OrderBy(remote => remote.Ordinal).ToArray();
            RepositoryRemoteRow[] hosted = remotes.Where(remote => remote.ConnectionId.HasValue).ToArray();
            Uri? cloneUrl = hosted.Select(remote => HttpsCloneUrl(remote.CloneUrl)).FirstOrDefault(url => url is not null);
            return new ManagedRepositoryCheckout(row.RepositoryId, row.CheckoutName, row.CheckoutName, row.Repository.ShortName,
                row.CheckoutPath, PublishedCheckoutPath.From(row.CheckoutPath, workspace.Folder, row.CheckoutName), cloneUrl,
                hosted.Select(remote => CatalogRowMapper.ToHosted(remote.ConnectionId, remote.RepositoryLocator, remote.ProviderIdentity)).ToArray())
            {
                KnownCloneUrl = remotes.FirstOrDefault() is { } primary ? HttpsCloneUrl(primary.CloneUrl) : null
            };
        }).ToArray();

        return new(workspace.Folder, rows);
    }

    private static RepositoryLinkResult Link(WorkspaceDbContext db, Guid workspaceId, WorkspaceLayout layout, string checkoutName,
        GitRepository candidate, CancellationToken cancellationToken)
    {
        (RepositoryLinkStatus status, Guid? matched) = AssessLink(db, workspaceId, layout, checkoutName, candidate, cancellationToken);
        if (status is RepositoryLinkStatus.Ready or RepositoryLinkStatus.AlreadyLinked && matched is { } existing
            && candidate.PrimaryRemote is { HostedTarget: not null } primary)
        {
            // A second host can sync a published clone before the verified linker records its provider identity.
            RefreshHostedRemote(db, candidate.OrganizationId, existing, primary);
        }

        if (status != RepositoryLinkStatus.Ready)
        {
            return new(status, matched);
        }

        Guid repositoryId = matched ?? candidate.Id;
        if (matched is null)
        {
            db.Repositories.Add(new RepositoryRow
            {
                RepositoryId = repositoryId,
                OrganizationId = candidate.OrganizationId,
                Origin = candidate.Origin,
                ShortName = candidate.ShortName,
                Remotes = candidate.Remotes.Select((remote, ordinal) => MakeRemote(candidate.OrganizationId, repositoryId, remote, ordinal)).ToList()
            });
        }

        new WorkspaceStore(db).AddCheckout(new WorkspaceRepositoryRow
        {
            WorkspaceId = workspaceId,
            RepositoryId = repositoryId,
            OrganizationId = candidate.OrganizationId,
            CheckoutName = checkoutName,
            CheckoutNameKey = NameKey(checkoutName)
        });
        return new(RepositoryLinkStatus.Linked, repositoryId);
    }

    private static (RepositoryLinkStatus Status, Guid? Match) AssessLink(WorkspaceDbContext db, Guid workspaceId,
        WorkspaceLayout layout, string checkoutName, GitRepository candidate, CancellationToken cancellationToken)
    {
        WorkspaceRow? workspace = FindWorkspace(db, workspaceId);
        if (workspace is null || candidate.OrganizationId != workspace.OrganizationId
            || !string.Equals(workspace.Folder, layout.Folder, s_pathComparison))
        {
            return (RepositoryLinkStatus.Changed, null);
        }

        if (!WorkspaceLayout.IsDirectoryName(checkoutName))
        {
            throw new ArgumentException("Use one portable checkout directory name.", nameof(checkoutName));
        }

        HostedRepositoryTarget? target = candidate.PrimaryRemote?.HostedTarget;
        if (target is not null && !ProviderConnectionStore.LinkedTo(db, workspaceId).Any(row =>
            row.ConnectionId == target.ConnectionId && row.OrganizationId == workspace.OrganizationId))
        {
            return (RepositoryLinkStatus.Changed, null);
        }

        Guid[] matching = MatchingRepositories(db, candidate, cancellationToken);
        if (matching.Length > 1)
        {
            // Several legacy repositories can share an origin. Assigning any one would choose whose history returns.
            return (RepositoryLinkStatus.RepositoryAssigned, null);
        }

        string nameKey = NameKey(checkoutName);
        WorkspaceRepositoryRow? named = db.WorkspaceRepositories.SingleOrDefault(row => row.WorkspaceId == workspaceId
            && row.CheckoutNameKey == nameKey);
        if (named is not null)
        {
            return named.CheckoutPath is null && string.Equals(named.CheckoutName, checkoutName, s_pathComparison)
                && (candidate.PrimaryRemote is null || matching is [Guid match] && match == named.RepositoryId)
                ? (RepositoryLinkStatus.AlreadyLinked, named.RepositoryId)
                : (RepositoryLinkStatus.NameTaken, null);
        }

        if (matching is [Guid retainedId])
        {
            return db.WorkspaceRepositories.Any(row => row.RepositoryId == retainedId)
                ? (RepositoryLinkStatus.RepositoryAssigned, null)
                : (RepositoryLinkStatus.Ready, retainedId);
        }

        return db.Repositories.Any(row => row.RepositoryId == candidate.Id)
            ? (RepositoryLinkStatus.RepositoryAssigned, null)
            : (RepositoryLinkStatus.Ready, null);
    }

    private static Guid[] MatchingRepositories(WorkspaceDbContext db, GitRepository candidate, CancellationToken cancellationToken)
    {
        if (candidate.PrimaryRemote is not { } source)
        {
            return [];
        }

        IQueryable<RepositoryRemoteRow> scoped = db.RepositoryRemotes.Where(row => row.OrganizationId == candidate.OrganizationId);
        string cloneUrl = source.CloneUrl.AbsoluteUri;
        IQueryable<RepositoryRemoteRow> sameUrl = scoped.Where(row => row.CloneUrl == cloneUrl);
        if (source.HostedTarget is { } target)
        {
            Guid[] pinned = CancellableRows.Read(scoped.Where(row => row.ConnectionId == target.ConnectionId), cancellationToken)
                .Where(row => HasSameIdentity(row, target))
                .Select(row => row.RepositoryId).Distinct().Take(2).ToArray();
            if (pinned.Length > 0)
            {
                return pinned;
            }

            // A provider can give a new repository an old URL. URL matching is safe only when no pin can contradict it.
            sameUrl = sameUrl.Where(row => !scoped.Any(other => other.RepositoryId == row.RepositoryId && other.ConnectionId != null));
        }

        return CancellableRows.Read(sameUrl.Select(row => row.RepositoryId).Distinct().Take(2), cancellationToken).ToArray();
    }

    private static void RefreshHostedRemote(WorkspaceDbContext db, Guid organizationId, Guid repositoryId, RepositoryRemote source)
    {
        HostedRepositoryTarget target = source.HostedTarget!;
        RepositoryRemoteRow[] retained = db.RepositoryRemotes.Where(row => row.RepositoryId == repositoryId)
            .OrderBy(row => row.Ordinal).ToArray();
        RepositoryRemoteRow[] matching = retained.Where(row => row.ConnectionId == target.ConnectionId && HasSameIdentity(row, target)).ToArray();
        if (matching.Length == 0)
        {
            int ordinal = retained.Length == 0 ? 0 : checked(retained[^1].Ordinal + 1);
            db.RepositoryRemotes.Add(MakeRemote(organizationId, repositoryId, source, ordinal));
            return;
        }

        // Match the native identity before refreshing labels so a rename preserves the original review identity.
        string identity = WriteIdentity(target.Identity);
        foreach (RepositoryRemoteRow row in matching)
        {
            row.CloneUrl = source.CloneUrl.AbsoluteUri;
            row.RepositoryLocator = target.RepositoryLocator;
            row.ProviderIdentity = identity;
        }
    }

    private static bool HasSameIdentity(RepositoryRemoteRow row, HostedRepositoryTarget target) =>
        StoredProviderIdentity.Read(row.ProviderIdentity) is { } retained
        && target.Identity.HasSameNativeId(retained.Provider, retained.NativeRepositoryId);

    private static RepositoryRemoteRow MakeRemote(Guid organizationId, Guid repositoryId, RepositoryRemote remote, int ordinal) => new()
    {
        RepositoryId = repositoryId,
        OrganizationId = organizationId,
        Ordinal = ordinal,
        CloneUrl = remote.CloneUrl.AbsoluteUri,
        ConnectionId = remote.HostedTarget?.ConnectionId,
        RepositoryLocator = remote.HostedTarget?.RepositoryLocator,
        ProviderIdentity = remote.HostedTarget is { } hosted ? WriteIdentity(hosted.Identity) : null
    };

    private static string WriteIdentity(RepositoryIdentity identity) =>
        StoredProviderIdentity.Write(new(identity.Provider, identity.Organization, identity.NativeRepositoryId));

    private static string NameKey(string checkoutName) => checkoutName.ToUpperInvariant();

    private static WorkspaceRow? FindWorkspace(WorkspaceDbContext db, Guid workspaceId) =>
        new WorkspaceStore(db).FindInOrganization(workspaceId, WorkspaceCatalogScope.OrganizationId);

    private static WorkspaceRepositoryRow? FindAssignment(WorkspaceDbContext db, Guid workspaceId, ManagedRepositoryCheckout checkout,
        WorkspaceRow? workspace, string? expectedFolder) =>
        workspace is not null && string.Equals(workspace.Folder, expectedFolder, s_pathComparison)
            ? db.WorkspaceRepositories.SingleOrDefault(row => row.WorkspaceId == workspaceId
                && row.OrganizationId == workspace.OrganizationId && row.RepositoryId == checkout.RepositoryId
                && row.CheckoutName == checkout.CheckoutName && row.CheckoutPath == checkout.StoredPath)
            : null;

    private static Uri? HttpsCloneUrl(string stored) =>
        Uri.TryCreate(stored, UriKind.Absolute, out Uri? address) && address.Scheme == Uri.UriSchemeHttps
            && address.Host.Length > 0 && address.UserInfo.Length == 0 && address.Query.Length == 0 && address.Fragment.Length == 0
            ? address : null;
}
