using System.Globalization;
using Epic.Workspace;
using Epic.Workspace.Contracts;
using Epic.Workspace.Domain;

namespace Epic.Infra.Git;

/// <summary>
/// Writes only to a managed clone or worktree after checking the derived destination on disk.
/// </summary>
public sealed class GitCheckoutWriter(IWorkspaceCheckoutFiles files) : IRepositoryCheckoutWriter, IRepositoryCloneWriter
{
    private static readonly TimeSpan s_cloneDeadline = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan s_fetchDeadline = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan s_worktreeDeadline = TimeSpan.FromMinutes(5);
    private readonly Func<GitCheckout, WorkspaceReviewHead, CancellationToken, Task> _fetchReview = FetchReviewAsync;

    /// <summary>
    /// Lets tests supply a fetched ref without opening a network connection.
    /// </summary>
    internal GitCheckoutWriter(IWorkspaceCheckoutFiles files, Func<GitCheckout, WorkspaceReviewHead, CancellationToken, Task> fetchReview)
        : this(files)
    {
        _fetchReview = fetchReview;
    }

    /// <summary>
    /// Clones into the staging folder of the operation and publishes it only after Git succeeds.
    /// </summary>
    public async Task CloneAsync(WorkspaceLayout layout, string checkoutName, Uri cloneUrl, Guid operationId,
        CancellationToken cancellationToken, Action<Action>? publish = null)
    {
        bool local = cloneUrl.IsAbsoluteUri && cloneUrl.IsFile && !cloneUrl.IsUnc && CheckoutLocation.IsLocal(cloneUrl.LocalPath);
        if (!local && !IsHttps(cloneUrl))
        {
            throw new WorkspaceWorktreeException("Git needs a resolved HTTPS repository or a local clone source.");
        }

        string target = layout.MainCheckoutPath(checkoutName);
        string temporary = layout.CloneStagingPath(operationId);
        RequireSafe(layout, target);
        RequireSafe(layout, temporary);
        if (!Directory.Exists(layout.Folder))
        {
            throw new WorkspaceWorktreeException("The workspace folder is missing. Update its location in Settings and try again.");
        }

        try
        {
            if (WorkspacePath.Attributes(target) is not null)
            {
                throw new WorkspaceWorktreeException("The checkout destination already exists. Refresh the repository list.");
            }

            Directory.CreateDirectory(layout.ReposPath());
            Directory.CreateDirectory(temporary);
            _ = await GitWriteCommand.RunAsync(temporary, [], ["clone", "--quiet", "--template=", "--no-recurse-submodules",
                "--", cloneUrl.AbsoluteUri, "."], s_cloneDeadline, local, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            RequireSafe(layout, target);
            if (publish is null)
            {
                Directory.Move(temporary, target);
            }
            else
            {
                publish(() => Directory.Move(temporary, target));
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new WorkspaceWorktreeException("Epic could not publish the cloned checkout. Check the workspace folder and try again.", error);
        }
        finally
        {
            if (publish is null)
            {
                _ = files.RemoveStagedClone(layout, operationId);
            }
        }
    }

    /// <summary>
    /// Adds a worktree for an existing branch or creates a new local branch at a resolved commit.
    /// </summary>
    public async Task<string> AddBranchAsync(WorkspaceLayout layout, string checkoutName, string branch, string? newBranchFrom,
        CancellationToken cancellationToken)
    {
        GitCheckout main = await OpenAsync(layout, checkoutName, cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrEmpty(branch) || branch[0] == '-' || !await ValidRefAsync(main, $"refs/heads/{branch}", cancellationToken).ConfigureAwait(false))
        {
            throw new WorkspaceWorktreeException("Enter a valid local branch name.");
        }

        string reference = newBranchFrom ?? $"refs/heads/{branch}";
        string? commit = await GitRevision.CommitAsync(main, reference, cancellationToken).ConfigureAwait(false);
        if (commit is null)
        {
            throw new WorkspaceWorktreeException("The requested branch or starting revision is unavailable locally.");
        }

        string target = AvailableWorktree(layout, checkoutName, WorkspaceLayout.WorktreeName(branch));
        string[] selection = newBranchFrom is null ? [] : ["-b", branch];
        string start = newBranchFrom is null ? branch : commit;
        await CreateWorktreeAsync(main, target, branch, commit, ["worktree", "add", "--quiet",
            "--no-guess-remote", .. selection, "--", target, start], cancellationToken).ConfigureAwait(false);
        return target;
    }

    /// <summary>
    /// Fetches one resolved ref and creates a detached worktree only at the expected immutable commit.
    /// </summary>
    public async Task<string> AddReviewAsync(WorkspaceLayout layout, string checkoutName, WorkspaceReviewHead head,
        CancellationToken cancellationToken)
    {
        GitCheckout main = await OpenAsync(layout, checkoutName, cancellationToken).ConfigureAwait(false);
        if (!IsHttps(head.FetchUrl) || !head.RefName.StartsWith("refs/", StringComparison.Ordinal)
            || !await ValidRefAsync(main, head.RefName, cancellationToken).ConfigureAwait(false))
        {
            throw new WorkspaceWorktreeException("The provider did not return an admissible pull request ref.");
        }

        await RequireSafeConfigurationAsync(main, true, cancellationToken).ConfigureAwait(false);
        await _fetchReview(main, head, cancellationToken).ConfigureAwait(false);
        string? fetched = await GitRevision.CommitAsync(main, "FETCH_HEAD", cancellationToken).ConfigureAwait(false);
        if (!string.Equals(fetched, head.Commit.Value, StringComparison.Ordinal))
        {
            throw new WorkspaceWorktreeException("The pull request head changed. Refresh the pull request and try again.");
        }

        string target = AvailableWorktree(layout, checkoutName, $"pr-{head.Number.ToString(CultureInfo.InvariantCulture)}");
        await CreateWorktreeAsync(main, target, null, head.Commit.Value, ["worktree", "add", "--quiet", "--detach",
            "--", target, head.Commit.Value], cancellationToken).ConfigureAwait(false);
        return target;
    }

    /// <summary>
    /// Removes only an admitted managed worktree.
    /// </summary>
    public async Task<bool> RemoveAsync(WorkspaceLayout layout, string checkoutName, string worktree, bool discardChanges,
        CancellationToken cancellationToken, string? directoryIdentity = null, Func<Task<bool>>? stillApproved = null)
    {
        GitCheckout main = await OpenAsync(layout, checkoutName, cancellationToken).ConfigureAwait(false);
        if (!files.IsManagedWorktree(layout, checkoutName, worktree))
        {
            throw new WorkspaceWorktreeException("Only a managed worktree can be removed here.");
        }

        if (stillApproved is not null && !await stillApproved().ConfigureAwait(false))
        {
            return false;
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (directoryIdentity is not null && !string.Equals(GitWorktreeTopology.ReadDirectoryIdentity(worktree), directoryIdentity, StringComparison.Ordinal))
        {
            throw new WorkspaceWorktreeException("The worktree changed after the deletion preview.");
        }

        string[] force = discardChanges ? ["--force"] : [];
        try
        {
            return await GitWriteCommand.RunAsync(main.Path, main.Overrides, ["worktree", "remove", .. force, "--", worktree],
                s_worktreeDeadline, false, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception error) when (error is OperationCanceledException or WorkspaceWorktreeException)
        {
            using var reconcile = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            if (await RemovedAsync(main, worktree, reconcile.Token).ConfigureAwait(false))
            {
                return true;
            }

            throw;
        }
    }

    /// <inheritdoc />
    public async Task<CheckoutDeletionInspection> InspectMissingAsync(WorkspaceLayout layout, string checkoutName,
        RepositoryWorktreeLocation location, CancellationToken cancellationToken)
    {
        GitCheckout main = await OpenAsync(layout, checkoutName, cancellationToken).ConfigureAwait(false);
        return await GitMissingWorktree.InspectAsync(main, location.Id, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<MissingWorktreeRemovalStatus> ForgetMissingAsync(WorkspaceLayout layout, string checkoutName,
        RepositoryWorktreeLocation location, string fingerprint, CancellationToken cancellationToken)
    {
        GitCheckout main = await OpenAsync(layout, checkoutName, cancellationToken).ConfigureAwait(false);
        return await GitMissingWorktree.ForgetAsync(main, location.Id, fingerprint, cancellationToken).ConfigureAwait(false);
    }

    private static async Task CreateWorktreeAsync(GitCheckout main, string target, string? branch, string commit,
        string[] command, CancellationToken cancellationToken)
    {
        try
        {
            _ = await GitWriteCommand.RunAsync(main.Path, main.Overrides, command, s_worktreeDeadline, false,
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception error) when (error is OperationCanceledException or WorkspaceWorktreeException)
        {
            // The checkout gate is still held. Read back this target without extending the lease or starting another write.
            using var reconcile = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            if (!await CreatedAsync(main, target, branch, commit, reconcile.Token).ConfigureAwait(false))
            {
                throw;
            }
        }
    }

    private static async Task<bool> CreatedAsync(GitCheckout main, string target, string? branch, string commit,
        CancellationToken cancellationToken)
    {
        try
        {
            RepositoryWorktreeLocation[] locations = await GitWorktreeReader.LocationsAsync(main, cancellationToken).ConfigureAwait(false);
            if (RepositoryWorktreeLocation.Resolve(locations, RepositoryWorktreeLocation.IdForPath(target)) is not { Missing: false } location
                || location.Branch != branch)
            {
                return false;
            }

            GitWorktreeTopology topology = await GitWorktreeTopology.OpenAsync(main, location.Path, cancellationToken).ConfigureAwait(false);
            return string.Equals(await GitRevision.CommitAsync(topology.Checkout, "HEAD", cancellationToken).ConfigureAwait(false),
                commit, StringComparison.Ordinal);
        }
        catch (Exception error) when (error is RepositoryChangesException or OperationCanceledException)
        {
            return false;
        }
    }

    private static async Task<bool> RemovedAsync(GitCheckout main, string target, CancellationToken cancellationToken)
    {
        try
        {
            RepositoryWorktreeLocation[] locations = await GitWorktreeReader.LocationsAsync(main, cancellationToken).ConfigureAwait(false);
            string id = RepositoryWorktreeLocation.IdForPath(target);
            return WorkspacePath.Attributes(target) is null && !locations.Any(location => location.Id == id);
        }
        catch (Exception error) when (error is RepositoryChangesException or OperationCanceledException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private async Task<GitCheckout> OpenAsync(WorkspaceLayout layout, string checkoutName, CancellationToken cancellationToken)
    {
        string main = layout.MainCheckoutPath(checkoutName);
        if (!files.IsManagedCheckout(layout, main))
        {
            throw new WorkspaceWorktreeException("This operation needs an accessible managed checkout.");
        }

        string metadata = Path.Join(main, ".git");
        foreach (string entry in new[] { "config", "config.worktree", "worktrees", "FETCH_HEAD", "refs", "objects", "index" })
        {
            RequireSafe(layout, Path.Join(metadata, entry));
        }

        if (WorkspacePath.Attributes(Path.Join(metadata, "commondir")) is not null)
        {
            throw new WorkspaceWorktreeException("The checkout's Git metadata must be inside the workspace folder.");
        }

        GitCheckout checkout = await GitDiffCommand.OpenAsync(main, cancellationToken).ConfigureAwait(false);
        await RequireSafeConfigurationAsync(checkout, false, cancellationToken).ConfigureAwait(false);
        return checkout;
    }

    private static string AvailableWorktree(WorkspaceLayout layout, string checkoutName, string slug)
    {
        for (var index = 1; index <= 1000; index++)
        {
            string name = index == 1 ? slug : $"{slug}-{index.ToString(CultureInfo.InvariantCulture)}";
            string target = layout.WorktreePath(checkoutName, name);
            RequireSafe(layout, target);
            if (WorkspacePath.Attributes(target) is null)
            {
                return target;
            }
        }

        throw new WorkspaceWorktreeException("No free worktree directory is available for this branch.");
    }

    private static void RequireSafe(WorkspaceLayout layout, string path)
    {
        if (!WorkspacePath.IsSafeDescendant(layout.Folder, path))
        {
            throw new WorkspaceWorktreeException("The managed destination is inaccessible or contains a filesystem link.");
        }
    }

    private static async Task FetchReviewAsync(GitCheckout checkout, WorkspaceReviewHead head, CancellationToken cancellationToken) =>
        _ = await GitWriteCommand.RunAsync(checkout.Path, checkout.Overrides, ["fetch", "--quiet", "--no-tags",
            "--no-recurse-submodules", "--no-auto-maintenance", "--", head.FetchUrl.AbsoluteUri, head.RefName],
            s_fetchDeadline, false, cancellationToken).ConfigureAwait(false);

    private static bool IsHttps(Uri address) =>
        address.IsAbsoluteUri && address.Scheme == Uri.UriSchemeHttps && address.Host.Length > 0
        && address.UserInfo.Length == 0 && address.Query.Length == 0 && address.Fragment.Length == 0;

    private static async Task<bool> ValidRefAsync(GitCheckout checkout, string reference, CancellationToken cancellationToken)
    {
        GitDiffResult result = await GitDiffCommand.RunAsync(checkout, ["check-ref-format", reference], 4096, null, cancellationToken).ConfigureAwait(false);
        return result.ExitCode == 0;
    }

    private static async Task RequireSafeConfigurationAsync(GitCheckout checkout, bool network, CancellationToken cancellationToken)
    {
        GitDiffResult result = await GitDiffCommand.RunAsync(checkout, ["config", "--list", "--show-scope", "--includes", "-z"],
            1024 * 1024, null, cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0 || result.Truncated)
        {
            throw new WorkspaceWorktreeException("Git could not check the repository's configuration.");
        }

        string[] fields = result.Output.Split('\0');
        for (var index = 0; index + 1 < fields.Length; index += 2)
        {
            if (fields[index] is not ("local" or "worktree"))
            {
                continue;
            }

            string key = fields[index + 1].Split('\n', 2)[0];
            if (key == "core.worktree")
            {
                throw new WorkspaceWorktreeException("The checkout's Git working directory must be derived from its managed location.");
            }

            // Use the operator's Git sign-in. A checkout's own config cannot select a helper or rewrite the admitted URL.
            if (network && (key.StartsWith("credential.", StringComparison.Ordinal) || key.StartsWith("url.", StringComparison.Ordinal)
                || key.StartsWith("http.", StringComparison.Ordinal) || key.StartsWith("core.gitproxy", StringComparison.Ordinal)))
            {
                throw new WorkspaceWorktreeException("Use installation Git settings for sign-in and network access to this checkout.");
            }
        }
    }
}
