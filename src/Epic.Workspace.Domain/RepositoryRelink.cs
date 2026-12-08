namespace Epic.Workspace.Domain;

/// <summary>
/// Names what linking a clone to a workspace under a checkout name comes to.
/// </summary>
public enum RepositoryRelinkOutcome
{
    /// <summary>
    /// No retained repository has the clone's origin. The candidate becomes a new repository.
    /// </summary>
    New,

    /// <summary>
    /// One retained repository without an assignment has the clone's origin. Assigning it brings its history back.
    /// </summary>
    Relink,

    /// <summary>
    /// The workspace already manages this clone under this name. Nothing is to be assigned.
    /// </summary>
    AlreadyLinked,

    /// <summary>
    /// Another checkout of the workspace holds the name.
    /// </summary>
    NameTaken,

    /// <summary>
    /// The retained repository with the clone's origin is assigned to a workspace.
    /// </summary>
    RepositoryAssigned,

    /// <summary>
    /// Several retained repositories share the clone's origin. Assigning any one would choose whose history returns.
    /// </summary>
    Ambiguous,

    /// <summary>A hosted repository shares this address and needs a provider identity check.</summary>
    HostedIdentityRequired
}

/// <summary>
/// Decides which repository a clone in the workspace folder belongs to, and whether it can be linked under a checkout name.
/// </summary>
/// <remarks>
/// A repository keeps its identity when its assignment is released, so its findings and evidence return
/// when the same origin is linked again. The decision reads only the objects it is given and changes
/// none of them. <see cref="Workspace.Link"/> still guards its own rules when the decision is carried out.
/// </remarks>
public sealed record RepositoryRelink
{
    private RepositoryRelink(RepositoryRelinkOutcome outcome, GitRepository? repository = null, WorkspaceRepository? assignment = null)
    {
        Outcome = outcome;
        Repository = repository;
        Assignment = assignment;
    }

    /// <summary>
    /// What linking comes to.
    /// </summary>
    public RepositoryRelinkOutcome Outcome { get; }

    /// <summary>
    /// The repository the clone belongs to: the candidate for <see cref="RepositoryRelinkOutcome.New"/>, the
    /// retained repository for <see cref="RepositoryRelinkOutcome.Relink"/>, and for
    /// <see cref="RepositoryRelinkOutcome.AlreadyLinked"/> the retained repository when the origin matched one.
    /// Null otherwise.
    /// </summary>
    public GitRepository? Repository { get; }

    /// <summary>
    /// The assignment that already holds the clone, for <see cref="RepositoryRelinkOutcome.AlreadyLinked"/>. Null otherwise.
    /// </summary>
    public WorkspaceRepository? Assignment { get; }

    /// <summary>
    /// Decides the link of one clone.
    /// </summary>
    /// <param name="workspace">The workspace whose folder holds the clone, with its current assignments.</param>
    /// <param name="checkoutName">The directory name of the clone.</param>
    /// <param name="candidate">
    /// A new, unassigned repository that describes the clone. Its primary remote is the clone's origin:
    /// hosted when a provider verified it, clone-only when it was read from the checkout, absent when the
    /// clone has no usable origin.
    /// </param>
    /// <param name="retained">
    /// The retained repositories that may share the origin, each with its remotes and its current
    /// assignment. Repositories of another organization are ignored.
    /// </param>
    /// <returns>The decision. See <see cref="RepositoryRelinkOutcome"/> for each case.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="WorkspaceRuleException">The checkout name is not one portable directory segment.</exception>
    /// <exception cref="InvalidOperationException">The candidate belongs to another organization than the workspace.</exception>
    /// <remarks>
    /// A hosted origin matches a retained repository that is pinned, through the same connection, to the
    /// same native repository. Only when no repository is pinned to it does the address count, and then
    /// only for a repository without any hosted remote: a provider can give a new repository an old
    /// address, so an address must not overrule a pin. Clone-only evidence can restore only local history.
    /// The name is judged before the assignment of the matched repository, so a clone that is linked
    /// already is reported as such.
    /// </remarks>
    public static RepositoryRelink Decide(Workspace workspace, string checkoutName, GitRepository candidate,
        IReadOnlyCollection<GitRepository> retained)
    {
        ArgumentNullException.ThrowIfNull(workspace);
        ArgumentNullException.ThrowIfNull(candidate);
        ArgumentNullException.ThrowIfNull(retained);
        WorkspaceGuard.CheckoutName(checkoutName);
        if (candidate.OrganizationId != workspace.OrganizationId)
        {
            throw new InvalidOperationException("The repository belongs to a different organization.");
        }

        candidate.EnsureOwner(workspace.Id);
        if (RequiresHostedIdentity(candidate, retained))
        {
            return new(RepositoryRelinkOutcome.HostedIdentityRequired);
        }

        GitRepository[] matches = Matches(candidate, retained);
        if (matches.Length > 1)
        {
            return new(RepositoryRelinkOutcome.Ambiguous);
        }

        GitRepository? match = matches.Length == 1 ? matches[0] : null;
        string nameKey = checkoutName.ToUpperInvariant();
        WorkspaceRepository? named = workspace.Repositories.FirstOrDefault(assignment => assignment.CheckoutNameKey == nameKey);
        if (named is not null)
        {
            // The name key ignores letter case on every host, while two folders can differ by case alone outside Windows.
            bool sameClone = named.Placement.IsManaged
                && string.Equals(named.CheckoutName, checkoutName, WorkspaceLayout.NameComparison)
                && (candidate.PrimaryRemote is null || match?.Id == named.RepositoryId);
            return sameClone ? new(RepositoryRelinkOutcome.AlreadyLinked, match, named) : new(RepositoryRelinkOutcome.NameTaken);
        }

        if (match is null)
        {
            return new(RepositoryRelinkOutcome.New, candidate);
        }

        return match.OwnerWorkspaceId == workspace.Id && match.Assignment is null
            ? new(RepositoryRelinkOutcome.Relink, match)
            : new(RepositoryRelinkOutcome.RepositoryAssigned);
    }

    /// <summary>
    /// Tells whether the candidate's origin can be assigned before considering the proposed checkout name.
    /// </summary>
    public static bool CanAssignOrigin(Guid workspaceId, GitRepository candidate, IReadOnlyCollection<GitRepository> retained) =>
        !RequiresHostedIdentity(candidate, retained) && (Matches(candidate, retained) switch
        {
            [] => true,
            [{ OwnerWorkspaceId: var owner, Assignment: null }] => owner == workspaceId,
            _ => false
        });

    private static bool RequiresHostedIdentity(GitRepository candidate, IReadOnlyCollection<GitRepository> retained) =>
        candidate.PrimaryRemote is { HostedTarget: null } origin && retained.Any(repository =>
            repository.OrganizationId == candidate.OrganizationId && repository.IsHosted && repository.HasCloneUrl(origin.CloneUrl));

    private static GitRepository[] Matches(GitRepository candidate, IReadOnlyCollection<GitRepository> retained)
    {
        if (candidate.PrimaryRemote is not { } origin)
        {
            return [];
        }

        GitRepository[] scoped = [.. retained.Where(repository => repository.OrganizationId == candidate.OrganizationId)
            .DistinctBy(repository => repository.Id)];
        if (origin.HostedTarget is not { } target)
        {
            return [.. scoped.Where(repository => !repository.IsHosted && repository.HasCloneUrl(origin.CloneUrl))];
        }

        GitRepository[] pinned = [.. scoped.Where(repository => repository.IsPinnedTo(target))];
        return pinned.Length > 0
            ? pinned
            : [.. scoped.Where(repository => !repository.IsHosted && repository.HasCloneUrl(origin.CloneUrl))];
    }
}
