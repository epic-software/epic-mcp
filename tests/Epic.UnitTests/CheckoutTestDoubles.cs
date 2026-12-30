using System.Globalization;
using Epic.Workspace;
using Epic.Workspace.Contracts;
using Epic.Workspace.Domain;

namespace Epic.UnitTests;

/// <summary>
/// The lifecycle of one quarantine taken by <see cref="FakeCheckoutDisk"/>.
/// </summary>
internal enum QuarantineState
{
    /// <summary>
    /// The folders are off the disk and wait for a decision.
    /// </summary>
    Quarantined,

    /// <summary>
    /// The folders are back on the disk.
    /// </summary>
    Restored,

    /// <summary>
    /// The folders are gone for good.
    /// </summary>
    Removed,
}

/// <summary>
/// Holds an in-memory picture of the checkouts and worktrees on disk, and answers the checkout file port from it
/// with the rules of the Git adapter.
/// </summary>
/// <remarks>
/// Paths are kept as given and compared with <see cref="WorkspaceLayout.NameComparison"/>. A worktree is also a
/// checkout, because it carries a Git marker. One lock serializes every call.
/// </remarks>
internal sealed class FakeCheckoutDisk : IWorkspaceCheckoutFiles
{
    private static readonly StringComparer s_comparer = StringComparer.FromComparison(WorkspaceLayout.NameComparison);
    private readonly Lock _gate = new();
    private readonly List<Entry> _entries = [];
    private readonly List<FakeQuarantine> _quarantines = [];
    private readonly List<StagedCloneRemoval> _stagedCloneRemovals = [];
    private readonly Dictionary<Guid, CheckoutCloneProof> _stagedProofs = [];
    private bool _failNextRemove;

    /// <summary>
    /// Simulates another process keeping the filesystem lock across work and cleanup.
    /// </summary>
    internal bool MutationBusy { get; set; }

    public IDisposable AcquireMutation(WorkspaceLayout layout, string checkoutName) =>
        MutationBusy ? throw new WorkspaceWorktreeException("The checkout is busy.") : new MemoryStream();

    public string? WorktreeRemovalJournalPath(WorkspaceLayout layout, string checkoutName) => null;

    public void RecoverWorktreeRemoval(WorkspaceLayout layout, string checkoutName) { }

    /// <summary>
    /// When set, <see cref="GitFolders"/> throws this exception.
    /// </summary>
    internal Exception? GitFoldersFailure { get; set; }

    /// <summary>
    /// When set, <see cref="Quarantine"/> throws this exception and moves nothing.
    /// </summary>
    internal Exception? QuarantineFailure { get; set; }

    /// <summary>
    /// Every quarantine taken so far, oldest first.
    /// </summary>
    internal IReadOnlyList<FakeQuarantine> Quarantines
    {
        get
        {
            lock (_gate)
            {
                return [.. _quarantines];
            }
        }
    }

    /// <summary>
    /// Every <see cref="RemoveStagedClone"/> call so far, oldest first.
    /// </summary>
    internal IReadOnlyList<StagedCloneRemoval> StagedCloneRemovals
    {
        get
        {
            lock (_gate)
            {
                return [.. _stagedCloneRemovals];
            }
        }
    }

    /// <summary>
    /// Places a clone below the layout's repos folder.
    /// </summary>
    /// <returns>The path of the clone.</returns>
    internal string AddManagedCheckout(WorkspaceLayout layout, string name, Guid? operationId = null)
    {
        string path = layout.MainCheckoutPath(name);
        lock (_gate)
        {
            CheckoutCloneProof? proof = operationId is { } id && _stagedProofs.Remove(id, out CheckoutCloneProof? staged) ? staged : null;
            Add(new Entry(path, false, proof));
        }

        return path;
    }

    /// <summary>
    /// Seals a clone that the writer double is about to publish.
    /// </summary>
    public CheckoutCloneProof SealClone(WorkspaceLayout layout, Guid operationId)
    {
        lock (_gate)
        {
            var proof = new CheckoutCloneProof(operationId.ToString("N"), Guid.NewGuid().ToString("N"));
            _stagedProofs.Add(operationId, proof);
            return proof;
        }
    }

    /// <summary>
    /// Compares the published checkout with the proof retained before its move.
    /// </summary>
    public CheckoutLinkDestination InspectLink(WorkspaceLayout layout, CheckoutLinkIntent link)
    {
        lock (_gate)
        {
            Entry? found = _entries.SingleOrDefault(entry => s_comparer.Equals(entry.Path, layout.MainCheckoutPath(link.CheckoutName)));
            return found is null ? CheckoutLinkDestination.Missing
                : found.Proof == link.Proof ? CheckoutLinkDestination.Verified : CheckoutLinkDestination.Conflict;
        }
    }

    /// <summary>
    /// Places a checkout at any path, managed or not.
    /// </summary>
    internal void AddCheckout(string path) => Add(new Entry(path, false));

    /// <summary>
    /// Places an extra worktree that belongs to a checkout of the layout.
    /// </summary>
    internal void AddManagedWorktree(WorkspaceLayout layout, string checkoutName, string path)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentException.ThrowIfNullOrEmpty(checkoutName);
        Add(new Entry(path, true));
    }

    /// <summary>
    /// Takes a checkout or worktree off the disk.
    /// </summary>
    internal void Remove(string path)
    {
        lock (_gate)
        {
            _entries.RemoveAll(entry => s_comparer.Equals(entry.Path, path));
        }
    }

    /// <summary>
    /// Tells whether anything with a Git marker sits at the path.
    /// </summary>
    internal bool Exists(string path)
    {
        lock (_gate)
        {
            return _entries.Any(entry => s_comparer.Equals(entry.Path, path));
        }
    }

    /// <summary>
    /// Makes the remove of the next quarantine taken throw an <see cref="IOException"/>.
    /// </summary>
    internal void FailNextQuarantineRemove()
    {
        lock (_gate)
        {
            _failNextRemove = true;
        }
    }

    /// <summary>
    /// Names the managed clones of the layout that do not start with a period, in ordinal order.
    /// </summary>
    public string[] GitFolders(WorkspaceLayout layout)
    {
        lock (_gate)
        {
            if (GitFoldersFailure is not null)
            {
                throw GitFoldersFailure;
            }

            return [.. _entries.Where(entry => !entry.IsWorktree && IsReposChild(layout, entry.Path))
                .Select(entry => Path.GetFileName(entry.Path))
                .Where(name => name.Length > 0 && name[0] != '.')
                .Order(StringComparer.Ordinal)];
        }
    }

    /// <summary>
    /// Tells whether a checkout or worktree sits at the path.
    /// </summary>
    public bool IsCheckout(string path) => Exists(path);

    /// <summary>
    /// Tells whether a clone sits at the path as a direct child of the layout's repos folder.
    /// </summary>
    public bool IsManagedCheckout(WorkspaceLayout layout, string path)
    {
        lock (_gate)
        {
            return IsReposChild(layout, path) && _entries.Any(entry => !entry.IsWorktree && s_comparer.Equals(entry.Path, path));
        }
    }

    /// <summary>
    /// Tells whether the path is a direct child of the checkout's managed worktrees folder.
    /// </summary>
    /// <remarks>
    /// Like the Git adapter, this judges the location only, so a missing worktree that Git still lists counts.
    /// </remarks>
    public bool IsManagedWorktree(WorkspaceLayout layout, string checkoutName, string path) =>
        WorkspaceLayout.IsDirectoryName(checkoutName)
        && s_comparer.Equals(Path.Join(layout.WorktreesPath(), checkoutName), Path.GetDirectoryName(path));

    /// <summary>
    /// Takes the managed clone and its managed worktrees off the disk and records the quarantine.
    /// </summary>
    internal ICheckoutQuarantine Quarantine(WorkspaceLayout layout, string checkoutName) => QuarantineAsync(layout, checkoutName,
        [.. _entries.Where(entry => entry.IsWorktree && IsManagedWorktree(layout, checkoutName, entry.Path)).Select(entry => entry.Path)],
        _ => Task.FromResult(true)).GetAwaiter().GetResult()!;

    public async Task<ICheckoutQuarantine?> QuarantineAsync(WorkspaceLayout layout, string checkoutName, IReadOnlyList<string> worktrees,
        Func<CheckoutDirectoryMove[], Task<bool>> retainAndRecheck, IReadOnlyDictionary<string, string>? inspected = null)
    {
        Entry[] moved;
        lock (_gate)
        {
            if (QuarantineFailure is not null)
            {
                throw QuarantineFailure;
            }

            string clone = layout.MainCheckoutPath(checkoutName);
            moved = [.. _entries.Where(entry => entry.IsWorktree
                ? worktrees.Contains(entry.Path, s_comparer)
                : s_comparer.Equals(clone, entry.Path))];
        }

        if (!await retainAndRecheck([.. moved.Select(entry => new CheckoutDirectoryMove(entry.Path, entry.Path + "-aside", entry.Path))]))
        {
            return null;
        }

        lock (_gate)
        {
            _entries.RemoveAll(moved.Contains);
            var quarantine = new FakeQuarantine(this, checkoutName, moved, _failNextRemove);
            _failNextRemove = false;
            _quarantines.Add(quarantine);
            return quarantine;
        }
    }

    public void RecoverQuarantine(WorkspaceLayout layout, CheckoutDeletionIntent deletion)
    {
        FakeQuarantine? quarantine = _quarantines.LastOrDefault(candidate => candidate.CheckoutName == deletion.CheckoutName);
        if (quarantine is not { State: QuarantineState.Quarantined })
        {
            return;
        }

        if (deletion.Released)
        {
            quarantine.Remove();
        }
        else
        {
            quarantine.Restore();
        }
    }

    /// <summary>
    /// Uses the managed folder as the identity of this in-memory disk.
    /// </summary>
    public string LayoutIdentity(WorkspaceLayout layout) => layout.Folder;

    /// <summary>
    /// Lets a test pause removal or advance the clock while cleanup owns the name.
    /// </summary>
    internal Action<Guid>? RemovingStage { get; set; }

    /// <inheritdoc />
    public bool RemoveStagedClone(WorkspaceLayout layout, Guid operationId)
    {
        ArgumentNullException.ThrowIfNull(layout);
        lock (_gate)
        {
            _stagedCloneRemovals.Add(new StagedCloneRemoval(layout.Folder, operationId));
        }

        RemovingStage?.Invoke(operationId);

        return true;
    }

    private void Add(Entry entry)
    {
        lock (_gate)
        {
            _entries.RemoveAll(existing => s_comparer.Equals(existing.Path, entry.Path));
            _entries.Add(entry);
        }
    }

    private static bool IsReposChild(WorkspaceLayout layout, string path) =>
        s_comparer.Equals(layout.ReposPath(), Path.GetDirectoryName(path));

    /// <summary>
    /// One folder with a Git marker.
    /// </summary>
    /// <param name="Path">The folder path, as given.</param>
    /// <param name="IsWorktree">Whether the folder is an extra worktree rather than a clone.</param>
    internal sealed record Entry(string Path, bool IsWorktree, CheckoutCloneProof? Proof = null);

    /// <summary>
    /// One removal of the staging folder of an abandoned clone.
    /// </summary>
    /// <param name="Folder">The layout's workspace folder.</param>
    /// <param name="OperationId">The abandoned operation whose staging folder was removed.</param>
    internal sealed record StagedCloneRemoval(string Folder, Guid OperationId);

    /// <summary>
    /// One quarantine: the folders it moved and what became of them.
    /// </summary>
    internal sealed class FakeQuarantine : ICheckoutQuarantine
    {
        private readonly FakeCheckoutDisk _disk;
        private readonly Entry[] _moved;
        private readonly bool _failRemove;

        /// <summary>
        /// Holds the folders moved off the disk.
        /// </summary>
        internal FakeQuarantine(FakeCheckoutDisk disk, string checkoutName, Entry[] moved, bool failRemove)
        {
            _disk = disk;
            CheckoutName = checkoutName;
            _moved = moved;
            _failRemove = failRemove;
        }

        /// <summary>
        /// The checkout name the quarantine was taken for.
        /// </summary>
        internal string CheckoutName { get; }

        /// <summary>
        /// The paths moved off the disk, the clone before its worktrees when both were present.
        /// </summary>
        internal string[] Paths => [.. _moved.Select(entry => entry.Path)];

        /// <summary>
        /// What became of the moved folders.
        /// </summary>
        internal QuarantineState State { get; private set; } = QuarantineState.Quarantined;

        /// <summary>
        /// Puts the moved folders back on the disk.
        /// </summary>
        public void Restore()
        {
            lock (_disk._gate)
            {
                _disk._entries.AddRange(_moved);
                State = QuarantineState.Restored;
            }
        }

        /// <summary>
        /// Drops the moved folders for good, or throws an <see cref="IOException"/> when the disk was told to fail.
        /// </summary>
        public void Remove()
        {
            lock (_disk._gate)
            {
                if (_failRemove)
                {
                    throw new IOException("The quarantined checkout could not be removed.");
                }

                State = QuarantineState.Removed;
            }
        }
    }
}

/// <summary>
/// Answers the worktree reader port from worktree locations, statistics and local-only work seeded per checkout.
/// </summary>
/// <remarks>
/// <see cref="ListAsync"/> lists the seeded locations in order, each with its seeded statistics or with none.
/// An unknown checkout gives empty results. Each method counts its calls.
/// </remarks>
internal sealed class FakeWorktreeReader : IRepositoryWorktreeReader
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, Checkout> _checkouts = new(StringComparer.FromComparison(WorkspaceLayout.NameComparison));

    /// <summary>
    /// When set, every method throws this exception after counting the call.
    /// </summary>
    internal Exception? Failure { get; set; }

    /// <summary>
    /// The number of <see cref="LocationsAsync"/> calls.
    /// </summary>
    internal int LocationsCalls { get; private set; }

    /// <summary>
    /// The number of <see cref="ListAsync"/> calls.
    /// </summary>
    internal int ListCalls { get; private set; }

    /// <summary>
    /// The number of <see cref="LocalOnlyWorkAsync"/> calls.
    /// </summary>
    internal int LocalOnlyWorkCalls { get; private set; }

    /// <summary>
    /// The calls of all three methods together.
    /// </summary>
    internal int TotalCalls => LocationsCalls + ListCalls + LocalOnlyWorkCalls;

    /// <summary>
    /// Replaces the worktree locations Git reports for a checkout.
    /// </summary>
    internal void SetLocations(string checkout, params RepositoryWorktreeLocation[] locations)
    {
        lock (_gate)
        {
            Checkout entry = Get(checkout);
            entry.Locations.Clear();
            entry.Locations.AddRange(locations);
        }
    }

    /// <summary>
    /// Appends one worktree location, or replaces the one at the same path.
    /// </summary>
    internal void AddLocation(string checkout, RepositoryWorktreeLocation location)
    {
        lock (_gate)
        {
            Checkout entry = Get(checkout);
            int index = entry.Locations.FindIndex(existing => SamePath(existing.Path, location.Path));
            if (index >= 0)
            {
                entry.Locations[index] = location;
            }
            else
            {
                entry.Locations.Add(location);
            }
        }
    }

    /// <summary>
    /// Drops the worktree location at a path.
    /// </summary>
    internal void RemoveLocation(string checkout, string path)
    {
        lock (_gate)
        {
            if (_checkouts.TryGetValue(checkout, out Checkout? entry))
            {
                entry.Locations.RemoveAll(location => SamePath(location.Path, path));
            }
        }
    }

    /// <summary>
    /// Sets the comparison base and the truncation flag that <see cref="ListAsync"/> reports.
    /// </summary>
    internal void SetComparison(string checkout, string? baseRef, bool truncated = false)
    {
        lock (_gate)
        {
            Checkout entry = Get(checkout);
            entry.BaseRef = baseRef;
            entry.Truncated = truncated;
        }
    }

    /// <summary>
    /// Sets the statistics of the worktree at the statistics' location path.
    /// </summary>
    internal void SetStatistics(string checkout, RepositoryWorktreeStatistics statistics)
    {
        lock (_gate)
        {
            Checkout entry = Get(checkout);
            entry.Statistics.RemoveAll(existing => SamePath(existing.Location.Path, statistics.Location.Path));
            entry.Statistics.Add(statistics);
        }
    }

    /// <summary>
    /// Sets the lines that <see cref="LocalOnlyWorkAsync"/> reports.
    /// </summary>
    internal void SetLocalOnlyWork(string checkout, params string[] lines)
    {
        lock (_gate)
        {
            Get(checkout).LocalOnlyWork = lines;
        }
    }

    /// <summary>
    /// Returns the seeded locations, or none for an unknown checkout.
    /// </summary>
    public Task<RepositoryWorktreeLocation[]> LocationsAsync(string checkout, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            LocationsCalls++;
            if (FailLocationsAfter is int successful && LocationsCalls > successful)
            {
                throw new RepositoryChangesException("Worktree registration temporarily unavailable.");
            }

            ThrowIfFailing();
            return Task.FromResult<RepositoryWorktreeLocation[]>(_checkouts.TryGetValue(checkout, out Checkout? entry) ? [.. entry.Locations] : []);
        }
    }

    /// <summary>
    /// Returns the seeded comparison with one row per location, or an empty list for an unknown checkout.
    /// </summary>
    public Task<RepositoryWorktreeList> ListAsync(string checkout, CancellationToken cancellationToken,
        Func<RepositoryWorktreeLocation, bool>? inspect = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            ListCalls++;
            ThrowIfFailing();
            if (!_checkouts.TryGetValue(checkout, out Checkout? entry))
            {
                return Task.FromResult(new RepositoryWorktreeList(null, false, []));
            }

            RepositoryWorktreeStatistics[] rows = [.. entry.Locations.Select(location =>
                entry.Statistics.FirstOrDefault(statistics => SamePath(statistics.Location.Path, location.Path)) is { } seeded
                    ? seeded with { Location = location }
                    : new RepositoryWorktreeStatistics(location))];
            return Task.FromResult(new RepositoryWorktreeList(entry.BaseRef, entry.Truncated, rows));
        }
    }

    /// <summary>
    /// Returns the seeded local-only work, or none for an unknown checkout.
    /// </summary>
    public Task<string[]> LocalOnlyWorkAsync(string checkout, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            LocalOnlyWorkCalls++;
            ThrowIfFailing();
            return Task.FromResult<string[]>(_checkouts.TryGetValue(checkout, out Checkout? entry) ? [.. entry.LocalOnlyWork] : []);
        }
    }

    internal int? FailLocationsAfter { get; set; }

    public async Task<CheckoutDeletionInspection> InspectDeletionAsync(string checkout, IReadOnlyList<RepositoryWorktreeLocation> targets,
        bool removingRepository, CancellationToken cancellationToken)
    {
        string[] local = await LocalOnlyWorkAsync(checkout, cancellationToken);
        lock (_gate)
        {
            string[] outside = removingRepository && _checkouts.TryGetValue(checkout, out Checkout? entry)
                ? [.. entry.Locations.Where(location => !SamePath(checkout, location.Path)
                    && !targets.Any(target => target.Id == location.Id)).Select(location => location.Branch ?? Path.GetFileName(location.Path))]
                : [];
            return new(string.Join('|', local.Concat(outside)), local, outside)
            {
                Directories = targets.ToDictionary(target => target.Path, target => target.Path, StringComparer.Ordinal)
            };
        }
    }

    private void ThrowIfFailing()
    {
        if (Failure is not null)
        {
            throw Failure;
        }
    }

    private Checkout Get(string checkout)
    {
        if (!_checkouts.TryGetValue(checkout, out Checkout? entry))
        {
            entry = new Checkout();
            _checkouts.Add(checkout, entry);
        }

        return entry;
    }

    private static bool SamePath(string left, string right) => string.Equals(left, right, WorkspaceLayout.NameComparison);

    /// <summary>
    /// The seeded Git facts of one checkout.
    /// </summary>
    private sealed class Checkout
    {
        /// <summary>
        /// The registered worktrees, main checkout first when seeded so.
        /// </summary>
        internal List<RepositoryWorktreeLocation> Locations { get; } = [];

        /// <summary>
        /// The statistics seeded per worktree path.
        /// </summary>
        internal List<RepositoryWorktreeStatistics> Statistics { get; } = [];

        /// <summary>
        /// The comparison base reported by the list.
        /// </summary>
        internal string? BaseRef { get; set; }

        /// <summary>
        /// Whether the list reports more worktrees than it holds.
        /// </summary>
        internal bool Truncated { get; set; }

        /// <summary>
        /// The local-only work lines.
        /// </summary>
        internal string[] LocalOnlyWork { get; set; } = [];
    }
}

/// <summary>
/// Performs the checkout writes on a <see cref="FakeCheckoutDisk"/> and a <see cref="FakeWorktreeReader"/>, and
/// records every call.
/// </summary>
/// <remarks>
/// A clone adds the managed checkout to the disk and registers it as the first location, on branch <c>main</c>.
/// A worktree gets the path the Git adapter would choose: the branch's worktree name or <c>pr-&lt;number&gt;</c>,
/// numbered from <c>-2</c> when the path is taken on the disk.
/// </remarks>
internal sealed class FakeCheckoutWriter(FakeCheckoutDisk disk, FakeWorktreeReader reader) : IRepositoryCheckoutWriter, IRepositoryCloneWriter
{
    private readonly Lock _gate = new();
    private readonly List<CloneCall> _clones = [];
    private readonly List<WorktreeCall> _worktrees = [];
    private readonly List<RemoveCall> _removals = [];
    private TaskCompletionSource? _cloneGate;
    private TaskCompletionSource _cloneEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>
    /// When set, <see cref="CloneAsync"/> records the call and throws this exception without touching the disk.
    /// </summary>
    internal Exception? CloneFailure { get; set; }

    /// <summary>
    /// When set, <see cref="AddBranchAsync"/> and <see cref="AddReviewAsync"/> record the call and throw this exception.
    /// </summary>
    internal Exception? WorktreeFailure { get; set; }

    /// <summary>
    /// What <see cref="RemoveAsync"/> returns. True removes the worktree from the disk and the reader.
    /// </summary>
    internal bool RemoveResult { get; set; } = true;

    /// <summary>
    /// The clone calls, oldest first.
    /// </summary>
    internal IReadOnlyList<CloneCall> Clones
    {
        get
        {
            lock (_gate)
            {
                return [.. _clones];
            }
        }
    }

    /// <summary>
    /// The branch and review worktree calls, oldest first.
    /// </summary>
    internal IReadOnlyList<WorktreeCall> Worktrees
    {
        get
        {
            lock (_gate)
            {
                return [.. _worktrees];
            }
        }
    }

    /// <summary>
    /// The remove calls, oldest first.
    /// </summary>
    internal IReadOnlyList<RemoveCall> Removals
    {
        get
        {
            lock (_gate)
            {
                return [.. _removals];
            }
        }
    }

    /// <summary>
    /// Completes when a clone call reaches the gate set by <see cref="HoldClones"/>.
    /// </summary>
    internal Task CloneEntered
    {
        get
        {
            lock (_gate)
            {
                return _cloneEntered.Task;
            }
        }
    }

    /// <summary>
    /// Makes later clones wait at a gate, after recording the call, until <see cref="ReleaseClones"/>.
    /// </summary>
    internal void HoldClones()
    {
        lock (_gate)
        {
            _cloneGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _cloneEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }
    }

    /// <summary>
    /// Lets every held clone finish and stops holding new ones.
    /// </summary>
    internal void ReleaseClones()
    {
        TaskCompletionSource? gate;
        lock (_gate)
        {
            gate = _cloneGate;
            _cloneGate = null;
        }

        gate?.TrySetResult();
    }

    /// <summary>
    /// Lets a test fail catalog persistence after the files have become visible.
    /// </summary>
    internal Action? AfterClonePublished { get; set; }

    /// <summary>
    /// Records the clone, waits at the gate when one is set, then adds the managed checkout to the disk and reader.
    /// </summary>
    public async Task CloneAsync(WorkspaceLayout layout, string checkoutName, Uri cloneUrl, Guid operationId,
        CancellationToken cancellationToken, Action<Action>? publish = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        TaskCompletionSource? gate;
        lock (_gate)
        {
            _clones.Add(new CloneCall(layout.Folder, checkoutName, cloneUrl, operationId));
            gate = _cloneGate;
            if (gate is not null)
            {
                _cloneEntered.TrySetResult();
            }
        }

        if (gate is not null)
        {
            await gate.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        if (CloneFailure is not null)
        {
            throw CloneFailure;
        }

        (publish ?? (action => action()))(() =>
        {
            string path = disk.AddManagedCheckout(layout, checkoutName, operationId);
            reader.AddLocation(path, new RepositoryWorktreeLocation(Id(), path, "main", false));
        });
        AfterClonePublished?.Invoke();
    }

    /// <summary>
    /// Creates a managed worktree on the branch and returns its path.
    /// </summary>
    public Task<string> AddBranchAsync(WorkspaceLayout layout, string checkoutName, string branch, string? newBranchFrom,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(AddWorktree(layout, checkoutName, WorkspaceLayout.WorktreeName(branch), branch,
            path => new WorktreeCall(layout.Folder, checkoutName, branch, newBranchFrom, null, path)));
    }

    /// <summary>
    /// Creates a detached managed worktree for the review head and returns its path.
    /// </summary>
    public Task<string> AddReviewAsync(WorkspaceLayout layout, string checkoutName, WorkspaceReviewHead head, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string slug = $"pr-{head.Number.ToString(CultureInfo.InvariantCulture)}";
        return Task.FromResult(AddWorktree(layout, checkoutName, slug, null,
            path => new WorktreeCall(layout.Folder, checkoutName, null, null, head, path)));
    }

    internal Action? BeforeRemove { get; set; }

    /// <summary>
    /// Records the removal and returns <see cref="RemoveResult"/>; true takes the worktree off the disk and the reader.
    /// </summary>
    public async Task<bool> RemoveAsync(WorkspaceLayout layout, string checkoutName, string worktree, bool discardChanges,
        CancellationToken cancellationToken, string? directoryIdentity = null, Func<Task<bool>>? stillApproved = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        BeforeRemove?.Invoke();
        if (stillApproved is not null && !await stillApproved())
        {
            return false;
        }

        bool result;
        lock (_gate)
        {
            _removals.Add(new RemoveCall(layout.Folder, checkoutName, worktree, discardChanges));
            result = RemoveResult;
        }

        if (result)
        {
            disk.Remove(worktree);
            reader.RemoveLocation(layout.MainCheckoutPath(checkoutName), worktree);
        }

        return result;
    }

    /// <inheritdoc />
    public Task<CheckoutDeletionInspection> InspectMissingAsync(WorkspaceLayout layout, string checkoutName, RepositoryWorktreeLocation location,
        CancellationToken cancellationToken) => Task.FromResult(new CheckoutDeletionInspection("stale", ["Retained Git metadata"], []));

    /// <inheritdoc />
    public Task<MissingWorktreeRemovalStatus> ForgetMissingAsync(WorkspaceLayout layout, string checkoutName, RepositoryWorktreeLocation location,
        string fingerprint, CancellationToken cancellationToken)
    {
        string checkout = layout.MainCheckoutPath(checkoutName);
        reader.RemoveLocation(checkout, location.Path);
        return Task.FromResult(MissingWorktreeRemovalStatus.Removed);
    }

    private string AddWorktree(WorkspaceLayout layout, string checkoutName, string slug, string? branch,
        Func<string?, WorktreeCall> call)
    {
        if (WorktreeFailure is not null)
        {
            lock (_gate)
            {
                _worktrees.Add(call(null));
            }

            throw WorktreeFailure;
        }

        string path = layout.WorktreePath(checkoutName, slug);
        for (var index = 2; disk.Exists(path); index++)
        {
            path = layout.WorktreePath(checkoutName, $"{slug}-{index.ToString(CultureInfo.InvariantCulture)}");
        }

        disk.AddManagedWorktree(layout, checkoutName, path);
        reader.AddLocation(layout.MainCheckoutPath(checkoutName), new RepositoryWorktreeLocation(Id(), path, branch, false));
        lock (_gate)
        {
            _worktrees.Add(call(path));
        }

        return path;
    }

    private static string Id() => Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture);

    /// <summary>
    /// One clone call.
    /// </summary>
    /// <param name="Folder">The layout's workspace folder.</param>
    /// <param name="CheckoutName">The checkout name.</param>
    /// <param name="CloneUrl">The address cloned from.</param>
    /// <param name="OperationId">The checkout operation that owns the clone and names its staging folder.</param>
    internal sealed record CloneCall(string Folder, string CheckoutName, Uri CloneUrl, Guid OperationId);

    /// <summary>
    /// One branch or review worktree call.
    /// </summary>
    /// <param name="Folder">The layout's workspace folder.</param>
    /// <param name="CheckoutName">The checkout name.</param>
    /// <param name="Branch">The branch, or null for a review.</param>
    /// <param name="NewBranchFrom">The starting revision of a new branch, if any.</param>
    /// <param name="Review">The review head, or null for a branch.</param>
    /// <param name="Path">The created worktree path, or null when the call failed.</param>
    internal sealed record WorktreeCall(string Folder, string CheckoutName, string? Branch, string? NewBranchFrom,
        WorkspaceReviewHead? Review, string? Path);

    /// <summary>
    /// One remove call.
    /// </summary>
    /// <param name="Folder">The layout's workspace folder.</param>
    /// <param name="CheckoutName">The checkout name.</param>
    /// <param name="Worktree">The worktree path asked to be removed.</param>
    /// <param name="DiscardChanges">Whether uncommitted changes may be discarded.</param>
    internal sealed record RemoveCall(string Folder, string CheckoutName, string Worktree, bool DiscardChanges);
}

/// <summary>
/// Answers the origin port from origins seeded per checkout path.
/// </summary>
internal sealed class FakeOriginReader : IWorkspaceCheckoutOriginReader
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, string> _origins = new(StringComparer.FromComparison(WorkspaceLayout.NameComparison));

    /// <summary>
    /// Sets the origin of a checkout path.
    /// </summary>
    internal void Set(string checkoutPath, string origin)
    {
        lock (_gate)
        {
            _origins[checkoutPath] = origin;
        }
    }

    /// <summary>
    /// Returns the seeded origin, or null for an unknown path.
    /// </summary>
    public Task<string?> ReadAsync(string checkoutPath, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            return Task.FromResult(_origins.GetValueOrDefault(checkoutPath));
        }
    }
}

/// <summary>
/// Answers the hosted repository port from repositories, list failures and addresses seeded per connection.
/// </summary>
/// <remarks>
/// Unknown input fails as the provider adapter does: an unparsed address is
/// <see cref="WorkspaceProviderFailure.InvalidRequest"/>, an unknown locator or ID is
/// <see cref="WorkspaceProviderFailure.NotFound"/>. A connection without seeded repositories lists none. Locators
/// and IDs compare ordinally. Head, branch, tree, file and run reads and a listing by page are not supported.
/// </remarks>
internal sealed class FakeHostedRepositories : IWorkspaceHostedRepositories, IWorkspaceHostedRepositoryDiscovery
{
    private readonly Lock _gate = new();
    private readonly List<(Guid ConnectionId, ResolvedHostedRepository Repository)> _repositories = [];
    private readonly Dictionary<Guid, WorkspaceProviderException> _listFailures = [];
    private readonly Dictionary<Uri, HostedRepositoryAddress> _addresses = [];

    /// <summary>
    /// The number of <see cref="ResolveAsync"/> and <see cref="ResolveByIdAsync"/> calls.
    /// </summary>
    internal int ResolveCalls { get; private set; }

    /// <summary>
    /// Makes a repository resolvable and listable through a connection.
    /// </summary>
    internal void AddRepository(Guid connectionId, ResolvedHostedRepository repository)
    {
        lock (_gate)
        {
            _repositories.Add((connectionId, repository));
        }
    }

    /// <summary>
    /// Makes listing through a connection throw the exception.
    /// </summary>
    internal void FailList(Guid connectionId, WorkspaceProviderException failure)
    {
        lock (_gate)
        {
            _listFailures[connectionId] = failure;
        }
    }

    /// <summary>
    /// Makes an exact address parse to the given result.
    /// </summary>
    internal void AddAddress(Uri address, HostedRepositoryAddress parsed)
    {
        lock (_gate)
        {
            _addresses[address] = parsed;
        }
    }

    /// <summary>
    /// Returns the address unchanged.
    /// </summary>
    public Uri NormalizeServiceUrl(string provider, Uri serviceUrl) => serviceUrl;

    /// <summary>
    /// Returns the seeded parse of the address, or throws an invalid-request failure.
    /// </summary>
    public HostedRepositoryAddress ParseAddress(Uri address)
    {
        lock (_gate)
        {
            return _addresses.TryGetValue(address, out HostedRepositoryAddress? parsed)
                ? parsed
                : throw WorkspaceProviderException.Invalid("Enter the HTTPS URL of a GitHub or Azure DevOps Services repository.");
        }
    }

    /// <summary>
    /// Returns the connection's repositories in seeding order, or throws its seeded failure.
    /// </summary>
    public Task<ResolvedHostedRepository[]> ListAsync(WorkspaceProviderConnection connection, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            if (_listFailures.TryGetValue(connection.Id, out WorkspaceProviderException? failure))
            {
                throw failure;
            }

            return Task.FromResult<ResolvedHostedRepository[]>([.. _repositories
                .Where(entry => entry.ConnectionId == connection.Id).Select(entry => entry.Repository)]);
        }
    }

    /// <summary>
    /// Not supported by this double.
    /// </summary>
    public Task<HostedRepositoryPage> ListPageAsync(WorkspaceProviderConnection connection, string? cursor, CancellationToken cancellationToken) =>
        throw new NotSupportedException("The checkout doubles do not list repositories by page.");

    /// <summary>
    /// Returns the connection's repository with the locator, or throws a not-found failure.
    /// </summary>
    public Task<ResolvedHostedRepository> ResolveAsync(WorkspaceProviderConnection connection, string locator, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(Resolve(connection, repository => string.Equals(repository.Locator, locator, StringComparison.Ordinal)));
    }

    /// <summary>
    /// Returns the connection's repository with the native ID, or throws a not-found failure.
    /// </summary>
    public Task<ResolvedHostedRepository> ResolveByIdAsync(WorkspaceProviderConnection connection, string nativeRepositoryId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(Resolve(connection,
            repository => string.Equals(repository.Identity.NativeRepositoryId, nativeRepositoryId, StringComparison.Ordinal)));
    }

    /// <summary>
    /// Not supported by this double.
    /// </summary>
    public Task<string> ReadHeadAsync(WorkspaceProviderConnection connection, ResolvedHostedRepository repository, string refName,
        CancellationToken cancellationToken) => throw new NotSupportedException("The checkout doubles do not read branch heads.");

    /// <summary>
    /// Not supported by this double.
    /// </summary>
    public Task<HostedBranch[]> ListBranchesAsync(WorkspaceProviderConnection connection, ResolvedHostedRepository repository,
        CancellationToken cancellationToken) => throw new NotSupportedException("The checkout doubles do not list branches.");

    /// <summary>
    /// Not supported by this double.
    /// </summary>
    public Task<HostedTree> ReadTreeAsync(WorkspaceProviderConnection connection, ResolvedHostedRepository repository, string commit,
        HostedTreeRequest request, CancellationToken cancellationToken) =>
        throw new NotSupportedException("The checkout doubles do not read trees.");

    /// <summary>
    /// Not supported by this double.
    /// </summary>
    public Task<HostedRunPage> ListRunsAsync(WorkspaceProviderConnection connection, ResolvedHostedRepository repository, int page,
        CancellationToken cancellationToken) => throw new NotSupportedException("The checkout doubles do not list runs.");

    /// <summary>
    /// Not supported by this double.
    /// </summary>
    public Task<HostedRunDetail> ReadRunAsync(WorkspaceProviderConnection connection, ResolvedHostedRepository repository, long runId,
        CancellationToken cancellationToken) => throw new NotSupportedException("The checkout doubles do not read runs.");

    /// <summary>
    /// Not supported by this double.
    /// </summary>
    public Task<HostedFile[]> ReadFilesAsync(WorkspaceProviderConnection connection, ResolvedHostedRepository repository, string commit,
        HostedFileRequest[] files, CancellationToken cancellationToken) =>
        throw new NotSupportedException("The checkout doubles do not read files.");

    private ResolvedHostedRepository Resolve(WorkspaceProviderConnection connection, Func<ResolvedHostedRepository, bool> match)
    {
        lock (_gate)
        {
            ResolveCalls++;
            return _repositories.Where(entry => entry.ConnectionId == connection.Id).Select(entry => entry.Repository)
                .FirstOrDefault(match) ?? throw WorkspaceProviderException.NotFound("The repository was not found.");
        }
    }
}

/// <summary>
/// Answers the provider connection port from connections seeded per workspace.
/// </summary>
/// <remarks>
/// <see cref="Register"/> matches provider ordinally and the address ignoring a trailing slash, and adds a new
/// connection when none matches, unless <see cref="RegisterReturnsNull"/> is set.
/// </remarks>
internal sealed class FakeProviderConnections : IWorkspaceProviderConnections
{
    private readonly Lock _gate = new();
    private readonly List<WorkspaceProviderConnection> _connections = [];

    /// <summary>
    /// When true, <see cref="Register"/> returns null and adds nothing, as for an unknown workspace.
    /// </summary>
    internal bool RegisterReturnsNull { get; set; }

    /// <summary>
    /// Seeds a connection for a workspace.
    /// </summary>
    /// <returns>The seeded connection.</returns>
    internal WorkspaceProviderConnection Add(Guid workspaceId, string provider, Uri serviceUrl)
    {
        var connection = new WorkspaceProviderConnection(Guid.NewGuid(), workspaceId, provider, serviceUrl);
        lock (_gate)
        {
            _connections.Add(connection);
        }

        return connection;
    }

    /// <summary>
    /// Returns the workspace's connection with the ID, or null.
    /// </summary>
    public WorkspaceProviderConnection? Find(Guid workspaceId, Guid connectionId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            return _connections.FirstOrDefault(connection => connection.WorkspaceId == workspaceId && connection.Id == connectionId);
        }
    }

    /// <summary>
    /// Returns the workspace's connections ordered by address.
    /// </summary>
    public WorkspaceProviderConnection[] List(Guid workspaceId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            return [.. _connections.Where(connection => connection.WorkspaceId == workspaceId)
                .OrderBy(connection => connection.ServiceUrl.AbsoluteUri, StringComparer.Ordinal)];
        }
    }

    /// <summary>
    /// Returns the workspace's matching connection, adds one when none matches, or returns null when switched to.
    /// </summary>
    public WorkspaceProviderConnection? Register(Guid workspaceId, string provider, Uri serviceUrl, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            if (RegisterReturnsNull)
            {
                return null;
            }

            string address = serviceUrl.AbsoluteUri.TrimEnd('/');
            WorkspaceProviderConnection? existing = _connections.FirstOrDefault(connection => connection.WorkspaceId == workspaceId
                && string.Equals(connection.Provider, provider, StringComparison.Ordinal)
                && string.Equals(connection.ServiceUrl.AbsoluteUri.TrimEnd('/'), address, StringComparison.Ordinal));
            if (existing is not null)
            {
                return existing;
            }

            var added = new WorkspaceProviderConnection(Guid.NewGuid(), workspaceId, provider, serviceUrl);
            _connections.Add(added);
            return added;
        }
    }
}

/// <summary>
/// Plays the host process for <see cref="CheckoutOperations"/>: runs started work on the thread pool, tracks
/// all work so a test can await it, and can stop or refuse as a host that shuts down.
/// </summary>
/// <remarks>
/// <see cref="Start"/> and <see cref="RunAsync"/> throw <see cref="ObjectDisposedException"/> once
/// <see cref="Refuse"/> or <see cref="StopAsync"/> was called. One lock serializes the bookkeeping.
/// </remarks>
/// <param name="hostId">The identity of the host, or null for a new one.</param>
internal sealed class FakeCheckoutScheduler(Guid? hostId = null) : ICheckoutOperationScheduler, IDisposable
{
    private readonly Lock _gate = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly List<Task> _running = [];
    private bool _refusing;

    /// <inheritdoc />
    public Guid HostId { get; } = hostId ?? Guid.NewGuid();

    /// <summary>
    /// The number of <see cref="Start"/> calls that were accepted.
    /// </summary>
    internal int Started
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
    /// The token the host cancels when it stops.
    /// </summary>
    internal CancellationToken Stopping => _stop.Token;

    /// <summary>
    /// Runs the work on the thread pool with the host token, or refuses when the host stops.
    /// </summary>
    public void Start(Func<CancellationToken, Task> work)
    {
        ArgumentNullException.ThrowIfNull(work);
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_refusing, this);
            Started++;
            _running.Add(Task.Run(() => work(_stop.Token)));
        }
    }

    /// <summary>
    /// Runs the work with a token that the request and the host stop, or refuses when the host stops.
    /// </summary>
    public async Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> work, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(work);
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationTokenSource linked;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_refusing, this);
            linked = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token, cancellationToken);
            _running.Add(completion.Task);
        }

        using (linked)
        {
            try
            {
                return await work(linked.Token).ConfigureAwait(false);
            }
            finally
            {
                completion.SetResult();
            }
        }
    }

    /// <summary>
    /// Awaits every piece of work started so far, also work that settling it started, and rethrows what escaped it.
    /// </summary>
    /// <returns>Completion when no tracked work runs any more.</returns>
    internal async Task SettleAsync()
    {
        Task[] pending;
        do
        {
            lock (_gate)
            {
                pending = [.. _running];
            }

            await Task.WhenAll(pending).ConfigureAwait(false);
        }
        while (pending.Length != Count());

        int Count()
        {
            lock (_gate)
            {
                return _running.Count;
            }
        }
    }

    /// <summary>
    /// Makes every later call throw <see cref="ObjectDisposedException"/>, as a disposed host does, without stopping running work.
    /// </summary>
    internal void Refuse()
    {
        lock (_gate)
        {
            _refusing = true;
        }
    }

    /// <summary>
    /// Stops the host: refuses new work, cancels the host token and awaits the running work.
    /// </summary>
    /// <returns>Completion when no tracked work runs any more.</returns>
    internal async Task StopAsync()
    {
        Refuse();
        await _stop.CancelAsync().ConfigureAwait(false);
        await SettleAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// Cancels the host token so no work outlives a test, and releases it.
    /// </summary>
    public void Dispose()
    {
        _stop.Cancel();
        _stop.Dispose();
    }
}
