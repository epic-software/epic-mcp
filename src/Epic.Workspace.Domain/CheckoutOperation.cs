namespace Epic.Workspace.Domain;

/// <summary>
/// Holds one checkout name of a workspace while a host works on it, and keeps the reason when that work failed.
/// </summary>
/// <remarks>
/// A workspace has at most one operation per checkout name, whatever the letter case. A running operation
/// belongs to the host that began it and holds the name only while that host renews it within
/// <see cref="Lease"/>. After that it is abandoned and the name is free. A failed operation holds nothing:
/// it reports its reason until the next operation takes the name, or until <see cref="FailureRetention"/>
/// has passed. Instances are not safe for concurrent use.
/// </remarks>
public sealed class CheckoutOperation
{
    private CheckoutOperation(Guid id, Guid workspaceId, string checkoutName, CheckoutOperationKind kind, string? subject,
        Guid hostId, DateTimeOffset heartbeat, string? failure, string? folder, string? layoutIdentity)
    {
        WorkspaceGuard.Text(checkoutName, "A checkout operation needs a checkout name.", nameof(checkoutName));
        if (id == Guid.Empty || workspaceId == Guid.Empty || hostId == Guid.Empty)
        {
            throw new WorkspaceRuleException("A checkout operation needs its own, its workspace's and its host's identity.", nameof(id));
        }

        if (!Enum.IsDefined(kind))
        {
            throw new WorkspaceRuleException("The kind of a checkout operation is unknown.", nameof(kind));
        }

        if (kind == CheckoutOperationKind.Change ? subject is not null : string.IsNullOrWhiteSpace(subject))
        {
            throw new WorkspaceRuleException("A link or a clone names what it clones, and a change names nothing.", nameof(subject));
        }

        if (failure is not null && (kind == CheckoutOperationKind.Change || string.IsNullOrWhiteSpace(failure)))
        {
            throw new WorkspaceRuleException("Only a link or a clone retains a failure, and a failure has a reason.", nameof(failure));
        }

        Id = id;
        WorkspaceId = workspaceId;
        CheckoutName = checkoutName;
        Kind = kind;
        Subject = subject;
        HostId = hostId;
        Heartbeat = heartbeat;
        Failure = failure;
        Folder = folder;
        LayoutIdentity = layoutIdentity;
    }

    /// <summary>
    /// How long a running operation holds its checkout name after the last renewal by its host.
    /// </summary>
    public static TimeSpan Lease { get; } = TimeSpan.FromMinutes(1);

    /// <summary>
    /// How long a failed operation reports its reason when no later operation takes the checkout name.
    /// </summary>
    public static TimeSpan FailureRetention { get; } = TimeSpan.FromHours(24);

    /// <summary>
    /// The identity of this operation. It also names the folder a clone is staged in.
    /// </summary>
    public Guid Id { get; }

    /// <summary>
    /// The workspace whose checkout name the operation holds.
    /// </summary>
    public Guid WorkspaceId { get; }

    /// <summary>
    /// The checkout name as the request gave it.
    /// </summary>
    public string CheckoutName { get; }

    /// <summary>
    /// The form of the checkout name that is unique in the workspace, by <see cref="NameKey"/>.
    /// </summary>
    public string CheckoutNameKey => NameKey(CheckoutName);

    /// <summary>
    /// What the operation does with the checkout.
    /// </summary>
    public CheckoutOperationKind Kind { get; }

    /// <summary>
    /// What a link or a clone clones, as its request named it, or null for a change.
    /// </summary>
    /// <remarks>Two requests of the same kind for the same checkout name are the same request when their subjects are equal, compared ordinally.</remarks>
    public string? Subject { get; }

    /// <summary>The original layout used by this operation, including after its lease expires.</summary>
    public string? Folder { get; private set; }

    /// <summary>The physical root identity captured before work could touch the layout.</summary>
    public string? LayoutIdentity { get; private set; }

    /// <summary>Releases the original layout after the operation has removed its staging files.</summary>
    public void ReleaseLayout()
    {
        Folder = null;
        LayoutIdentity = null;
    }

    /// <summary>
    /// The host process that began the operation and is the only one to renew or end it.
    /// </summary>
    public Guid HostId { get; }

    /// <summary>
    /// When the host last renewed the operation, or when the operation failed.
    /// </summary>
    public DateTimeOffset Heartbeat { get; private set; }

    /// <summary>
    /// The reason the operation failed, in words for the user, or null while it runs.
    /// </summary>
    public string? Failure { get; private set; }

    /// <summary>
    /// True once the operation has failed and holds its name no longer.
    /// </summary>
    public bool HasFailed => Failure is not null;

    /// <summary>
    /// Gives the form of a checkout name by which operations and assignments are unique in a workspace.
    /// </summary>
    /// <param name="checkoutName">A checkout name.</param>
    /// <returns>The name in invariant upper case, as <see cref="WorkspaceRepository.CheckoutNameKey"/> gives it.</returns>
    /// <exception cref="ArgumentNullException">The name is null.</exception>
    public static string NameKey(string checkoutName)
    {
        ArgumentNullException.ThrowIfNull(checkoutName);
        return checkoutName.ToUpperInvariant();
    }

    /// <summary>
    /// Begins an operation on a checkout name that is free.
    /// </summary>
    /// <param name="workspaceId">The workspace of the checkout.</param>
    /// <param name="checkoutName">The checkout name to hold. Not blank.</param>
    /// <param name="kind">What the operation does.</param>
    /// <param name="subject">What a link or a clone clones. Null for a change, not blank otherwise.</param>
    /// <param name="hostId">The host process that runs the operation.</param>
    /// <param name="now">The current time, which starts the lease.</param>
    /// <param name="operationId">The identity allocated before admission commits, or null to allocate one here.</param>
    /// <param name="folder">The original layout used for the operation.</param>
    /// <param name="layoutIdentity">The observed physical identity of the original layout.</param>
    /// <returns>A running operation with a new identity.</returns>
    /// <exception cref="WorkspaceRuleException">An identity is empty, the name is blank, the kind is unknown, or the subject does not fit the kind.</exception>
    /// <remarks>Whether the name is free is decided by <see cref="Admit"/> on the operation that holds it.</remarks>
    public static CheckoutOperation Begin(Guid workspaceId, string checkoutName, CheckoutOperationKind kind, string? subject,
        Guid hostId, DateTimeOffset now, Guid? operationId = null, string? folder = null, string? layoutIdentity = null) =>
        new(operationId ?? Guid.NewGuid(), workspaceId, checkoutName, kind, subject, hostId, now, null, folder, layoutIdentity);

    /// <summary>
    /// Rebuilds a retained operation.
    /// </summary>
    /// <param name="id">The identity of the operation.</param>
    /// <param name="workspaceId">The workspace of the checkout.</param>
    /// <param name="checkoutName">The checkout name it holds or held.</param>
    /// <param name="kind">What the operation does.</param>
    /// <param name="subject">What a link or a clone clones, or null for a change.</param>
    /// <param name="hostId">The host process that began it.</param>
    /// <param name="heartbeat">The last renewal, or the time of the failure.</param>
    /// <param name="failure">The reason it failed, or null while it runs.</param>
    /// <param name="folder">The original layout, while it is needed for recovery.</param>
    /// <param name="layoutIdentity">The retained physical identity of that layout.</param>
    /// <returns>The operation in its retained state.</returns>
    /// <exception cref="WorkspaceRuleException">
    /// An identity is empty, the name is blank, the kind is unknown, the subject does not fit the kind, or
    /// a change carries a failure.
    /// </exception>
    public static CheckoutOperation Restore(Guid id, Guid workspaceId, string checkoutName, CheckoutOperationKind kind,
        string? subject, Guid hostId, DateTimeOffset heartbeat, string? failure, string? folder = null, string? layoutIdentity = null) =>
        new(id, workspaceId, checkoutName, kind, subject, hostId, heartbeat, failure, folder, layoutIdentity);

    /// <summary>
    /// Tells whether the operation holds its checkout name at a moment.
    /// </summary>
    /// <param name="now">The current time.</param>
    /// <returns>True while the operation runs and its host renewed it within <see cref="Lease"/>.</returns>
    public bool Holds(DateTimeOffset now) => !HasFailed && now - Heartbeat <= Lease;

    /// <summary>
    /// Tells whether nothing depends on the operation any more, so it can be removed.
    /// </summary>
    /// <param name="now">The current time.</param>
    /// <returns>
    /// True for a running operation whose host let the lease pass, which is abandoned, and for a failed
    /// operation that is older than <see cref="FailureRetention"/>.
    /// </returns>
    public bool IsStale(DateTimeOffset now) => now - Heartbeat > (HasFailed ? FailureRetention : Lease);

    /// <summary>
    /// Decides what a new request for this checkout name gets.
    /// </summary>
    /// <param name="kind">What the new request does.</param>
    /// <param name="subject">What the new request clones, or null for a change.</param>
    /// <param name="now">The current time.</param>
    /// <returns>
    /// <see cref="CheckoutAdmission.Take"/> when this operation failed or was abandoned,
    /// <see cref="CheckoutAdmission.Join"/> when it runs the same link or clone, and
    /// <see cref="CheckoutAdmission.Refuse"/> when it runs anything else.
    /// </returns>
    public CheckoutAdmission Admit(CheckoutOperationKind kind, string? subject, DateTimeOffset now)
    {
        if (!Holds(now))
        {
            return CheckoutAdmission.Take;
        }

        return kind != CheckoutOperationKind.Change && kind == Kind && string.Equals(subject, Subject, StringComparison.Ordinal)
            ? CheckoutAdmission.Join
            : CheckoutAdmission.Refuse;
    }

    /// <summary>
    /// Records that the host still runs the operation.
    /// </summary>
    /// <param name="now">The current time, from which the lease runs again.</param>
    /// <exception cref="InvalidOperationException">The operation has failed.</exception>
    public void Renew(DateTimeOffset now)
    {
        if (HasFailed)
        {
            throw new InvalidOperationException("A failed checkout operation cannot be renewed.");
        }

        Heartbeat = now;
    }

    /// <summary>
    /// Ends a link or a clone with a reason that stays readable for the user.
    /// </summary>
    /// <param name="reason">The reason, in words for the user. Not blank.</param>
    /// <param name="now">The current time, from which the reason is retained.</param>
    /// <exception cref="WorkspaceRuleException">The reason is null or blank.</exception>
    /// <exception cref="InvalidOperationException">The operation is a change, whose caller gets the failure itself.</exception>
    public void Fail(string reason, DateTimeOffset now)
    {
        WorkspaceGuard.Text(reason, "A checkout failure needs a reason.", nameof(reason));
        if (Kind == CheckoutOperationKind.Change)
        {
            throw new InvalidOperationException("A change reports its failure to its caller and retains none.");
        }

        Failure = reason;
        Heartbeat = now;
    }
}

/// <summary>
/// Tells what a checkout operation does with the checkout it holds.
/// </summary>
public enum CheckoutOperationKind
{
    /// <summary>
    /// Clones a repository that the workspace does not track yet, and tracks it when the clone is complete.
    /// </summary>
    Link,

    /// <summary>
    /// Replaces the missing managed clone of a repository that the workspace tracks.
    /// </summary>
    Clone,

    /// <summary>
    /// Changes a checkout within one request: a worktree, an adoption, a deletion or the tracking of a found clone.
    /// </summary>
    Change
}

/// <summary>
/// Tells what a request gets when an operation is retained for its checkout name.
/// </summary>
public enum CheckoutAdmission
{
    /// <summary>
    /// The name is free. The new operation replaces the retained one, which failed or was abandoned.
    /// </summary>
    Take,

    /// <summary>
    /// A host runs the same link or clone already. The request follows that operation.
    /// </summary>
    Join,

    /// <summary>
    /// A host works on the checkout. The request is refused.
    /// </summary>
    Refuse
}
