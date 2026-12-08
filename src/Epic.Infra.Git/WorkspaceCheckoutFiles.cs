using Epic.Workspace;
using Epic.Workspace.Contracts;
using Epic.Workspace.Domain;

namespace Epic.Infra.Git;

/// <summary>
/// Locates managed checkout directories and quarantines a repository before its assignment is released.
/// </summary>
public sealed class WorkspaceCheckoutFiles : IWorkspaceCheckoutFiles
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
                ? [.. Directory.EnumerateDirectories(root).Where(path => Path.GetFileName(path)[0] != '.'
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

    /// <summary>
    /// Requires a direct repository directory with local Git metadata for managed writes.
    /// </summary>
    public bool IsManagedCheckout(WorkspaceLayout layout, string path) =>
        WorkspacePath.Comparer.Equals(layout.ReposPath(), Path.GetDirectoryName(path))
        && WorkspacePath.IsSafeDescendant(layout.Folder, Path.Join(path, ".git"))
        && Directory.Exists(Path.Join(path, ".git"));

    /// <summary>
    /// Requires a direct worktree directory within this checkout's allocated subtree, excluding links.
    /// </summary>
    public bool IsManagedWorktree(WorkspaceLayout layout, string checkoutName, string path) =>
        WorkspaceLayout.IsDirectoryName(checkoutName)
        && WorkspacePath.Comparer.Equals(Path.Join(layout.WorktreesPath(), checkoutName), Path.GetDirectoryName(path))
        && WorkspacePath.IsSafeDescendant(layout.Folder, Path.Join(path, ".git"));

    /// <summary>
    /// Moves both managed folders on the same volume before any catalog write.
    /// </summary>
    public ICheckoutQuarantine Quarantine(WorkspaceLayout layout, string checkoutName)
    {
        string clone = layout.MainCheckoutPath(checkoutName);
        string worktrees = Path.Join(layout.WorktreesPath(), checkoutName);
        var moves = new List<(string Original, string Aside)>();
        var quarantine = new CheckoutQuarantine(moves);
        try
        {
            foreach (string original in new[] { clone, worktrees })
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
                Directory.Move(original, aside);
                moves.Add((original, aside));
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or WorkspaceWorktreeException)
        {
            quarantine.Restore();
            throw new WorkspaceWorktreeException("Epic could not move the checkout folders. Close tools using them and try again.", error);
        }

        return quarantine;
    }

    /// <summary>
    /// Removes the staging folder of an abandoned clone when it lies in the workspace folder without a link on its way.
    /// </summary>
    public void RemoveStagedClone(WorkspaceLayout layout, Guid operationId)
    {
        string staged = layout.CloneStagingPath(operationId);
        if (!WorkspacePath.IsSafeDescendant(layout.Folder, staged))
        {
            return;
        }

        try
        {
            RemoveTree(staged);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // A tool still holds a file. The folder has a period in front of its name, so nothing reads it as a checkout.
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

    private sealed class CheckoutQuarantine(List<(string Original, string Aside)> moves) : ICheckoutQuarantine
    {
        public void Restore()
        {
            try
            {
                foreach ((string original, string aside) in moves.AsEnumerable().Reverse())
                {
                    Directory.Move(aside, original);
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                throw new WorkspaceWorktreeException("Epic could not restore a moved checkout. The checkout data is still in the workspace folder.", error);
            }
        }

        public void Remove()
        {
            foreach ((string _, string aside) in moves)
            {
                RemoveTree(aside);
            }
        }
    }
}
