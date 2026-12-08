using System.Globalization;
using Epic.Workspace;
using Epic.Workspace.Contracts;
using Epic.Workspace.Domain;

namespace Epic.Infra.Git;

/// <summary>
/// Writes only to a managed clone or worktree after checking the derived destination on disk.
/// </summary>
public sealed class GitCheckoutWriter(IWorkspaceCheckoutFiles files) : IRepositoryCheckoutWriter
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
            WorkspaceCheckoutFiles.RemoveTree(temporary);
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
        _ = await GitWriteCommand.RunAsync(main.Path, main.Overrides, ["worktree", "add", "--quiet",
            "--no-guess-remote", .. selection, "--", target, start], s_worktreeDeadline, false, cancellationToken).ConfigureAwait(false);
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
        _ = await GitWriteCommand.RunAsync(main.Path, main.Overrides, ["worktree", "add", "--quiet", "--detach",
            "--", target, head.Commit.Value], s_worktreeDeadline, false, cancellationToken).ConfigureAwait(false);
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
        return await GitWriteCommand.RunAsync(main.Path, main.Overrides, ["worktree", "remove", .. force, "--", worktree],
            s_worktreeDeadline, false, cancellationToken).ConfigureAwait(false);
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
