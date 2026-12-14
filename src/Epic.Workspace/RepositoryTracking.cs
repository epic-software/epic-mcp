using Epic.Workspace.Contracts;
using Epic.Workspace.Domain;
using WorkspaceAggregate = Epic.Workspace.Domain.Workspace;

namespace Epic.Workspace;

/// <summary>
/// Records a clone in the workspace folder as a checkout of the workspace, under the identity its repository already has when Epic knows it.
/// </summary>
/// <remarks>
/// <see cref="RepositoryRelink"/> decides. This use case loads what the decision reads, applies the
/// decision through the aggregates and stores the result, all in one write, so two hosts that track the
/// same clone record one identity. Instances hold no mutable state and are safe for concurrent calls.
/// </remarks>
/// <param name="store">Loads the workspace and the retained repositories, and stores the assignment.</param>
public sealed class RepositoryTracking(IWorkspaceCheckoutStore store)
{
    /// <summary>
    /// Tells what <see cref="Track(Guid, WorkspaceLayout, string, GitRepository, CancellationToken)"/> would decide now, without storing anything or reserving the name.
    /// </summary>
    /// <param name="workspaceId">The workspace whose folder will hold the clone.</param>
    /// <param name="layout">The layout the caller is about to clone into.</param>
    /// <param name="checkoutName">The portable folder segment of the checkout.</param>
    /// <param name="candidate">An unassigned repository whose primary remote, if any, names the origin of the clone.</param>
    /// <param name="cancellationToken">Cancels the storage read.</param>
    /// <returns>
    /// <see cref="RepositoryLinkStatus.Ready"/> when the clone could be assigned, or the reason it could not.
    /// A workspace that is unknown, outside the host's workspace limit, in another folder by now, or that
    /// does not use the candidate's connection gives <see cref="RepositoryLinkStatus.Changed"/>.
    /// </returns>
    /// <exception cref="WorkspaceRuleException">The checkout name is not one portable directory name.</exception>
    /// <exception cref="Contracts.WorkspaceStorageException">The retained state cannot be read.</exception>
    public RepositoryLinkStatus Check(Guid workspaceId, WorkspaceLayout layout, string checkoutName, GitRepository candidate,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(candidate);
        return store.Read(reader => Plan(reader, workspaceId, layout, checkoutName, candidate).Status, cancellationToken);
    }

    /// <summary>
    /// Assigns the clone to the workspace: under its retained identity when Epic knows the repository, as a new repository otherwise.
    /// </summary>
    /// <param name="workspaceId">The workspace whose folder contains the clone.</param>
    /// <param name="layout">The layout in which the caller found the clone.</param>
    /// <param name="checkoutName">The portable folder segment of the checkout.</param>
    /// <param name="candidate">An unassigned repository whose primary remote, if any, names the origin of the clone.</param>
    /// <param name="cancellationToken">Cancels the storage operation before commit.</param>
    /// <returns>
    /// <see cref="RepositoryLinkStatus.Linked"/> with the assigned identity, <see cref="RepositoryLinkStatus.AlreadyLinked"/>
    /// with the identity that already holds this clone, or the reason nothing was assigned.
    /// </returns>
    /// <remarks>
    /// A candidate that a provider verified also brings the retained repository up to date: its hosted remote
    /// takes the current address, locator and identity, which is how a rename is followed and how a clone that
    /// another host tracked first gets its provider identity.
    /// </remarks>
    /// <exception cref="WorkspaceRuleException">The checkout name is not one portable directory name, or it starts with a period.</exception>
    /// <exception cref="Contracts.WorkspaceStorageException">The retained state cannot be read or written.</exception>
    public RepositoryLinkResult Track(Guid workspaceId, WorkspaceLayout layout, string checkoutName, GitRepository candidate,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(candidate);
        return store.Write(writer => Track(writer, workspaceId, layout, checkoutName, candidate), cancellationToken);
    }

    /// <summary>
    /// Selects the catalog identity to retain with a pending publication.
    /// </summary>
    internal static (RepositoryLinkStatus Status, Guid? RepositoryId, bool RelinksExisting) Plan(IWorkspaceCheckoutReader reader, Guid workspaceId, WorkspaceLayout layout,
        string checkoutName, GitRepository candidate)
    {
        if (Admit(reader, workspaceId, layout, checkoutName, candidate) is not { Decision: var decision })
        {
            return (RepositoryLinkStatus.Changed, null, false);
        }

        Guid? repositoryId = RepositoryId(decision);
        if (reader.Links(workspaceId).Any(link => !CheckoutLinkRecovery.Matches(link, checkoutName, candidate)
            && ConflictsWithLink(link, checkoutName, candidate, repositoryId)))
        {
            return (RepositoryLinkStatus.RecoveryPending, null, false);
        }

        return (Status(decision.Outcome), repositoryId, decision.Outcome == RepositoryRelinkOutcome.Relink);
    }

    /// <summary>
    /// Assigns the clone inside a caller-owned write, optionally enforcing its publication identity.
    /// </summary>
    internal static RepositoryLinkResult Track(IWorkspaceCheckoutWriter writer, Guid workspaceId, WorkspaceLayout layout,
        string checkoutName, GitRepository candidate, CheckoutLinkIntent? publication = null)
    {
        if (Admit(writer, workspaceId, layout, checkoutName, candidate) is not { } admitted)
        {
            return new(RepositoryLinkStatus.Changed);
        }

        RepositoryRelink decision = admitted.Decision;
        Guid? repositoryId = RepositoryId(decision);
        if (publication is { } link && (repositoryId != link.RepositoryId
            || link.RelinksExisting && decision.Outcome == RepositoryRelinkOutcome.New))
        {
            return new(RepositoryLinkStatus.Changed);
        }

        if (writer.Links(workspaceId).Any(other => other.Id != publication?.Id
            && ConflictsWithLink(other, checkoutName, candidate, repositoryId)))
        {
            return new(RepositoryLinkStatus.RecoveryPending);
        }

        switch (decision.Outcome)
        {
            case RepositoryRelinkOutcome.New:
                admitted.Workspace.Link(candidate, checkoutName);
                writer.AddAssignment(candidate);
                return new(RepositoryLinkStatus.Linked, candidate.Id);
            case RepositoryRelinkOutcome.Relink:
                GitRepository retained = decision.Repository!;
                Refresh(writer, retained, candidate, admitted.Connection);
                admitted.Workspace.Link(retained, checkoutName);
                writer.AddAssignment(retained);
                return new(RepositoryLinkStatus.Linked, retained.Id);
            case RepositoryRelinkOutcome.AlreadyLinked:
                if (decision.Repository is { } tracked)
                {
                    Refresh(writer, tracked, candidate, admitted.Connection);
                }

                return new(RepositoryLinkStatus.AlreadyLinked, decision.Assignment!.RepositoryId);
            default:
                return new(Status(decision.Outcome));
        }
    }

    internal static GitRepository HostedCandidate(ProviderConnection connection, ResolvedHostedRepository resolved, string? shortKey = null,
        Guid? repositoryId = null)
    {
        var candidate = new GitRepository(repositoryId ?? Guid.NewGuid(), connection.OrganizationId,
            connection.Provider == RemoteProvider.GitHub ? RepositoryOrigin.GitHub : RepositoryOrigin.AzureDevOps,
            string.IsNullOrWhiteSpace(shortKey) ? null : shortKey);
        candidate.LinkHostedRemote(resolved.CloneUrl, connection, resolved.Locator,
            new(resolved.Identity.Provider, resolved.Identity.Organization, resolved.Identity.NativeRepositoryId));
        return candidate;
    }

    // Null means the workspace no longer grants the operation the caller prepared for.
    private static Admission? Admit(IWorkspaceCheckoutReader reader, Guid workspaceId, WorkspaceLayout layout, string checkoutName,
        GitRepository candidate)
    {
        WorkspaceCheckouts? current = reader.Find(workspaceId);
        if (current is null || candidate.OrganizationId != current.Workspace.OrganizationId
            || !string.Equals(current.Workspace.Folder, layout.Folder, StringComparison.Ordinal))
        {
            return null;
        }

        if (!WorkspaceLayout.IsDirectoryName(checkoutName))
        {
            throw new WorkspaceRuleException("Use one portable checkout directory name.", nameof(checkoutName));
        }

        ProviderConnection? connection = null;
        if (candidate.PrimaryRemote?.HostedTarget is { } target)
        {
            connection = reader.FindConnection(workspaceId, target.ConnectionId);
            if (connection is null)
            {
                return null;
            }
        }

        return new(current.Workspace, connection,
            RepositoryRelink.Decide(current.Workspace, checkoutName, candidate, reader.SharingRemote(candidate)));
    }

    private static bool ConflictsWithLink(CheckoutLinkIntent link, string checkoutName, GitRepository candidate, Guid? repositoryId) =>
        CheckoutOperation.NameKey(link.CheckoutName) == CheckoutOperation.NameKey(checkoutName)
        || link.RepositoryId == repositoryId
        || candidate.PrimaryRemote is { } origin && (origin.HostedTarget is { Identity: { } identity } target
            ? link.ConnectionId == target.ConnectionId && link.Identity.HasSameNativeId(identity)
            : link.CloneUrl == origin.CloneUrl);

    private static Guid? RepositoryId(RepositoryRelink decision) => decision.Assignment?.RepositoryId ?? decision.Repository?.Id;

    // A verified publication can restore the repository at a new provider address.
    private static void Refresh(IWorkspaceCheckoutWriter writer, GitRepository retained, GitRepository candidate, ProviderConnection? connection)
    {
        if (connection is not null && candidate.PrimaryRemote is { HostedTarget: { Identity: { } identity } target } origin
            && retained.TryRefreshHostedRemote(origin.CloneUrl, connection, target.RepositoryLocator, identity))
        {
            writer.SaveRemotes(retained);
        }
    }

    private static RepositoryLinkStatus Status(RepositoryRelinkOutcome outcome) => outcome switch
    {
        RepositoryRelinkOutcome.New or RepositoryRelinkOutcome.Relink => RepositoryLinkStatus.Ready,
        RepositoryRelinkOutcome.AlreadyLinked => RepositoryLinkStatus.AlreadyLinked,
        RepositoryRelinkOutcome.NameTaken => RepositoryLinkStatus.NameTaken,
        RepositoryRelinkOutcome.HostedIdentityRequired => RepositoryLinkStatus.HostedIdentityRequired,
        // Several retained repositories can share an origin. Assigning any one would choose whose history returns.
        _ => RepositoryLinkStatus.RepositoryAssigned
    };

    private sealed record Admission(WorkspaceAggregate Workspace, ProviderConnection? Connection, RepositoryRelink Decision);
}

/// <summary>
/// States what tracking a clone decided, and the repository identity it concerns.
/// </summary>
/// <param name="Status">Whether the clone was assigned, was assigned already, or why it was not.</param>
/// <param name="RepositoryId">The identity that holds the clone when it is linked or was linked already, otherwise null.</param>
public sealed record RepositoryLinkResult(RepositoryLinkStatus Status, Guid? RepositoryId = null);

/// <summary>
/// Explains whether a clone in the workspace folder can be, or was, assigned without replacing another checkout.
/// </summary>
public enum RepositoryLinkStatus
{
    /// <summary>The clone can be assigned as things stand. Nothing is reserved.</summary>
    Ready,

    /// <summary>The clone was assigned.</summary>
    Linked,

    /// <summary>The same managed checkout is already assigned here.</summary>
    AlreadyLinked,

    /// <summary>Another checkout of the workspace has the name.</summary>
    NameTaken,

    /// <summary>The repository is assigned elsewhere, or several retained repositories share its origin.</summary>
    RepositoryAssigned,

    /// <summary>The workspace or its folder no longer grants this operation.</summary>
    Changed,

    /// <summary>
    /// A pending verified publication must be resolved before another assignment can use the checkout or origin.
    /// </summary>
    RecoveryPending,

    /// <summary>The origin must be verified by its provider before hosted history can be restored.</summary>
    HostedIdentityRequired
}
