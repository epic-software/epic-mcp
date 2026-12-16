using System.Security.Cryptography;
using System.Text;
using Epic.Workspace;
using Epic.Workspace.Contracts;
using Epic.Workspace.Domain;

namespace Epic.Infra.Git;

/// <summary>
/// Locates managed checkout directories and quarantines a repository before its assignment is released.
/// </summary>
public sealed class WorkspaceCheckoutFiles : IWorkspaceCheckoutFiles, IWorkspaceDeletionFiles
{
    /// <summary>
    /// Lists non-temporary direct children that contain a Git marker and traverse no filesystem links.
    /// </summary>
    public string[] GitFolders(WorkspaceLayout layout)
    {
        string root = layout.ReposPath();
        try
        {
            return WorkspacePath.IsSafeDescendant(layout.Folder, root) && Directory.Exists(root)
                ? [.. Directory.EnumerateDirectories(root).Where(path => WorkspaceLayout.IsManagedCheckoutName(Path.GetFileName(path))
                    && IsManagedCheckout(layout, path)).Select(Path.GetFileName).OfType<string>().Order(StringComparer.Ordinal)]
                : [];
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new WorkspaceWorktreeException("Epic could not read the workspace repositories folder.", error);
        }
    }

    /// <summary>
    /// Checks the marker without invoking Git.
    /// </summary>
    public bool IsCheckout(string path) => Directory.Exists(Path.Join(path, ".git")) || File.Exists(Path.Join(path, ".git"));

    /// <inheritdoc />
    public string LayoutIdentity(WorkspaceLayout layout)
    {
        try
        {
            if (Path.GetDirectoryName(layout.Folder) is { } parent && WorkspacePath.IsSafeDescendant(parent, layout.Folder))
            {
                return DirectoryIdentity.Read(layout.Folder).ToString();
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            throw new WorkspaceWorktreeException("Epic could not verify the workspace folder.", error);
        }

        throw new WorkspaceWorktreeException("Epic could not verify the workspace folder.");
    }

    /// <summary>
    /// Requires a direct repository directory with local Git metadata for managed writes.
    /// </summary>
    public bool IsManagedCheckout(WorkspaceLayout layout, string path) =>
        WorkspacePath.Comparer.Equals(layout.ReposPath(), Path.GetDirectoryName(path))
        && WorkspacePath.IsSafeDescendant(layout.Folder, Path.Join(path, ".git"))
        && Directory.Exists(Path.Join(path, ".git"));

    /// <inheritdoc/>
    public bool HasCheckoutEntry(WorkspaceLayout layout, string checkoutName)
    {
        string path = layout.MainCheckoutPath(checkoutName);
        if (!WorkspacePath.IsSafeDescendant(layout.Folder, path))
        {
            throw new WorkspaceWorktreeException("Epic could not verify the checkout path.");
        }
        if (WorkspacePath.Attributes(path) is not null)
        {
            return true;
        }

        string worktrees = Path.Join(layout.WorktreesPath(), checkoutName);
        if (!WorkspacePath.IsSafeDescendant(layout.Folder, worktrees)
            || (Directory.Exists(worktrees) && Directory.EnumerateFileSystemEntries(worktrees).Any()))
        {
            throw new WorkspaceWorktreeException($"Restore the main checkout {checkoutName} so Epic can verify its worktrees.");
        }
        return false;
    }

    /// <inheritdoc />
    public bool IsAbsent(string path) => WorkspacePath.Attributes(path) is null;

    /// <summary>
    /// Requires a direct worktree directory within this checkout's allocated subtree, excluding links.
    /// </summary>
    public bool IsManagedWorktree(WorkspaceLayout layout, string checkoutName, string path) =>
        WorkspaceLayout.IsDirectoryName(checkoutName)
        && WorkspacePath.Comparer.Equals(Path.Join(layout.WorktreesPath(), checkoutName), Path.GetDirectoryName(path))
        && WorkspacePath.IsSafeDescendant(layout.Folder, Path.Join(path, ".git"));

    /// <inheritdoc />
    public IDisposable AcquireMutation(WorkspaceLayout layout, string checkoutName)
    {
        string key = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(CheckoutOperation.NameKey(checkoutName))));
        string gate = Path.Join(layout.ReposPath(), $".epic-lock-{key}");
        if (!WorkspacePath.IsSafeDescendant(layout.Folder, gate))
        {
            throw new WorkspaceWorktreeException("The checkout mutation lock is outside the managed repositories folder.");
        }

        try
        {
            Directory.CreateDirectory(layout.ReposPath());
            return File.Open(gate, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new WorkspaceWorktreeException("The checkout mutation lock is unavailable. Try again after the other checkout operation ends.", error);
        }
    }

    /// <inheritdoc />
    public string? WorktreeRemovalJournalPath(WorkspaceLayout layout, string checkoutName)
    {
        string checkout = layout.MainCheckoutPath(checkoutName);
        return IsManagedCheckout(layout, checkout) && new GitWorktreeRemovalJournal(checkout).Exists
            ? GitWorktreeRemovalJournal.RelativePath : null;
    }

    /// <inheritdoc />
    public void RecoverWorktreeRemoval(WorkspaceLayout layout, string checkoutName)
    {
        string checkout = layout.MainCheckoutPath(checkoutName);
        if (IsManagedCheckout(layout, checkout))
        {
            new GitWorktreeRemovalJournal(checkout).Recover();
        }
    }

    private static string LinkSeal(Guid operationId) => $"epic-checkout-link-{operationId:N}";

    /// <inheritdoc />
    public CheckoutCloneProof SealClone(WorkspaceLayout layout, Guid operationId)
    {
        string checkout = layout.CloneStagingPath(operationId);
        string git = Path.Join(checkout, ".git");
        string seal = Path.Join(git, LinkSeal(operationId));
        if (!WorkspacePath.IsSafeDescendant(layout.Folder, seal))
        {
            throw new WorkspaceWorktreeException("The staged Git directory is outside the managed workspace.");
        }

        try
        {
            CheckoutCloneProof proof = ReadCloneProof(checkout, git);
            using FileStream stream = File.Open(seal, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            stream.Flush(flushToDisk: true);
            return proof;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new WorkspaceWorktreeException("Epic could not retain evidence of the staged checkout.", error);
        }
    }

    /// <inheritdoc />
    public CheckoutLinkDestination InspectLink(WorkspaceLayout layout, CheckoutLinkIntent link)
    {
        string checkout = layout.MainCheckoutPath(link.CheckoutName);
        string git = Path.Join(checkout, ".git");
        string seal = Path.Join(git, LinkSeal(link.Id));
        try
        {
            if (!WorkspacePath.IsSafeDescendant(layout.Folder, seal))
            {
                return CheckoutLinkDestination.Conflict;
            }

            if (WorkspacePath.Attributes(checkout) is null)
            {
                return CheckoutLinkDestination.Missing;
            }

            if (link.Proof.GitConfiguration is null || ReadCloneProof(checkout, git) != link.Proof
                || WorkspacePath.Attributes(seal) is not { } attributes
                || (attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint | FileAttributes.Device)) != 0)
            {
                return CheckoutLinkDestination.Conflict;
            }

            return ReadCloneProof(checkout, git) == link.Proof
                ? CheckoutLinkDestination.Verified : CheckoutLinkDestination.Conflict;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return CheckoutLinkDestination.Conflict;
        }
    }

    private static CheckoutCloneProof ReadCloneProof(string checkout, string git)
    {
        string config = Path.Join(git, "config");
        if (!WorkspacePath.IsSafeDescendant(checkout, config))
        {
            throw new IOException("The staged Git configuration is unavailable.");
        }

        using FileStream stream = File.OpenRead(config);
        return new(DirectoryIdentity.Read(checkout).ToString(), DirectoryIdentity.Read(git).ToString(),
            Convert.ToHexStringLower(SHA256.HashData(stream)));
    }

    /// <summary>
    /// Moves each admitted target on the same volume before publishing the assignment release.
    /// </summary>
    public Task<ICheckoutQuarantine?> QuarantineAsync(WorkspaceLayout layout, string checkoutName, IReadOnlyList<string> worktrees,
        Func<CheckoutDirectoryMove[], Task<bool>> retainAndRecheck, IReadOnlyDictionary<string, string>? inspected = null) =>
        QuarantineAsync(layout, checkoutName, worktrees, retainAndRecheck, inspected, beforeMove: null);

    /// <inheritdoc />
    public Task<ICheckoutQuarantine?> StageAsync(WorkspaceLayout layout, string checkoutName, IReadOnlyList<string> worktrees,
        Func<CheckoutDirectoryMove[], Task<bool>> retainAndRecheck, IReadOnlyDictionary<string, string> inspected,
        Func<CheckoutDirectoryMove, Task> beforeMove) =>
        QuarantineAsync(layout, checkoutName, worktrees, retainAndRecheck, inspected, beforeMove);

    private async Task<ICheckoutQuarantine?> QuarantineAsync(WorkspaceLayout layout, string checkoutName, IReadOnlyList<string> worktrees,
        Func<CheckoutDirectoryMove[], Task<bool>> retainAndRecheck, IReadOnlyDictionary<string, string>? inspected,
        Func<CheckoutDirectoryMove, Task>? beforeMove)
    {
        string clone = layout.MainCheckoutPath(checkoutName);
        if (worktrees.Any(path => !IsManagedWorktree(layout, checkoutName, path)))
        {
            throw new WorkspaceWorktreeException("A registered worktree moved before deletion.");
        }

        var planned = new List<CheckoutDirectoryMove>();
        try
        {
            foreach (string original in worktrees.Append(clone))
            {
                if (!WorkspacePath.IsSafeDescendant(layout.Folder, original))
                {
                    throw new WorkspaceWorktreeException("A managed checkout path is inaccessible or contains a filesystem link.");
                }

                if (!Directory.Exists(original))
                {
                    continue;
                }

                VerifyRemovable(original);
                string aside = Path.Join(Path.GetDirectoryName(original), $".epic-deleted-{Guid.NewGuid():N}");
                string identity = DirectoryIdentity.Read(original).ToString();
                if (inspected is not null && (!inspected.TryGetValue(original, out string? expected)
                    || !string.Equals(expected, identity, StringComparison.Ordinal)))
                {
                    throw new WorkspaceWorktreeException("A checkout directory changed after the deletion preview.");
                }

                planned.Add(new(original, aside, identity));
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or WorkspaceWorktreeException)
        {
            throw new WorkspaceWorktreeException("Epic could not prepare the checkout folders for deletion. Close tools using them and try again.", error);
        }

        if (!await retainAndRecheck(planned.ToArray()).ConfigureAwait(false))
        {
            return null;
        }

        var quarantine = new CheckoutQuarantine(layout, checkoutName, planned);
        try
        {
            foreach (CheckoutDirectoryMove move in planned)
            {
                if (beforeMove is not null)
                {
                    await beforeMove(move).ConfigureAwait(false);
                }

                RequireMove(layout, checkoutName, move);
                RequireIdentity(move.Original, move.Identity);
                Directory.Move(move.Original, move.Aside);
            }

            return quarantine;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or WorkspaceWorktreeException
            or RepositoryChangesException or OperationCanceledException or WorkspaceDeletionException)
        {
            quarantine.Restore();
            if (error is OperationCanceledException)
            {
                throw;
            }

            throw new WorkspaceWorktreeException("Epic could not move the checkout folders. Close tools using them and try again.", error);
        }
    }

    /// <inheritdoc />
    public void RecoverQuarantine(WorkspaceLayout layout, CheckoutDeletionIntent deletion)
    {
        if (!WorkspacePath.Comparer.Equals(layout.Folder, deletion.Folder))
        {
            throw new WorkspaceWorktreeException("The interrupted deletion belongs to another workspace folder.");
        }

        var quarantine = new CheckoutQuarantine(layout, deletion.CheckoutName, deletion.Moves);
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
    /// Removes the staging folder of an abandoned clone when it lies in the workspace folder without a link on its way.
    /// </summary>
    public bool RemoveStagedClone(WorkspaceLayout layout, Guid operationId)
    {
        string staged = layout.CloneStagingPath(operationId);
        try
        {
            if (!WorkspacePath.IsSafeDescendant(layout.Folder, staged))
            {
                return false;
            }

            RemoveTree(staged);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static void VerifyRemovable(string root)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        foreach (string path in Directory.EnumerateFileSystemEntries(root))
        {
            FileAttributes? attributes = WorkspacePath.Attributes(path);
            if (attributes is null || (attributes & FileAttributes.ReparsePoint) != 0)
            {
                continue;
            }

            if ((attributes & FileAttributes.Directory) != 0)
            {
                VerifyRemovable(path);
            }
            else
            {
                // A directory can be renamed while a child handle still denies deletion.
                using FileStream probe = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None);
            }
        }
    }

    /// <summary>
    /// Removes files and directories without following links and clears read-only flags on regular files.
    /// </summary>
    internal static void RemoveTree(string path)
    {
        FileAttributes? attributes = WorkspacePath.Attributes(path);
        if (attributes is null)
        {
            return;
        }

        if ((attributes & FileAttributes.Directory) == 0)
        {
            if ((attributes & FileAttributes.ReparsePoint) == 0 && (attributes & FileAttributes.ReadOnly) != 0)
            {
                File.SetAttributes(path, attributes.Value & ~FileAttributes.ReadOnly);
            }

            File.Delete(path);
            return;
        }

        if ((attributes & FileAttributes.ReparsePoint) == 0)
        {
            foreach (string child in Directory.EnumerateFileSystemEntries(path))
            {
                RemoveTree(child);
            }
        }

        Directory.Delete(path);
    }

    private static void RequireMove(WorkspaceLayout layout, string checkoutName, CheckoutDirectoryMove move)
    {
        string? originalParent = Path.GetDirectoryName(move.Original);
        if (!WorkspacePath.IsSafeDescendant(layout.Folder, move.Original)
            || !WorkspacePath.IsSafeDescendant(layout.Folder, move.Aside)
            || !WorkspacePath.Comparer.Equals(originalParent, Path.GetDirectoryName(move.Aside))
            || !Path.GetFileName(move.Aside).StartsWith(".epic-deleted-", StringComparison.Ordinal)
            || !(WorkspacePath.Comparer.Equals(move.Original, layout.MainCheckoutPath(checkoutName))
                || WorkspacePath.Comparer.Equals(originalParent, Path.Join(layout.WorktreesPath(), checkoutName))))
        {
            throw new WorkspaceWorktreeException("A checkout quarantine path changed. Its files were left in place.");
        }
    }

    private static void RequireIdentity(string path, string expected)
    {
        if (!string.Equals(DirectoryIdentity.Read(path).ToString(), expected, StringComparison.Ordinal))
        {
            throw new WorkspaceWorktreeException("A checkout directory changed during deletion. Its files were left in place.");
        }
    }

    private sealed class CheckoutQuarantine(WorkspaceLayout layout, string checkoutName, IReadOnlyList<CheckoutDirectoryMove> moves)
        : ICheckoutQuarantine
    {
        public void Restore()
        {
            try
            {
                foreach (CheckoutDirectoryMove move in moves.Reverse())
                {
                    RequireMove(layout, checkoutName, move);
                    if (WorkspacePath.Attributes(move.Aside) is null)
                    {
                        // A missing quarantine only proves recovery when the original identity is present.
                        RequireIdentity(move.Original, move.Identity);
                        continue;
                    }

                    RequireIdentity(move.Aside, move.Identity);
                    Directory.Move(move.Aside, move.Original);
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                throw new WorkspaceWorktreeException("Epic could not restore a moved checkout. The checkout data is still in the workspace folder.", error);
            }
        }

        public void Remove()
        {
            foreach (CheckoutDirectoryMove move in moves)
            {
                RequireMove(layout, checkoutName, move);
                if (WorkspacePath.Attributes(move.Aside) is not null)
                {
                    RequireIdentity(move.Aside, move.Identity);
                    RemoveTree(move.Aside);
                }
            }
        }
    }
}
