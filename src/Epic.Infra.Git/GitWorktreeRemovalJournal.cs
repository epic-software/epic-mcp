using Epic.Workspace.Contracts;

namespace Epic.Infra.Git;

/// <summary>
/// Records a stale registration's original name and approval state by atomically moving it between Git metadata directories.
/// </summary>
internal sealed class GitWorktreeRemovalJournal(string checkout)
{
    /// <summary>
    /// Names the journal relative to the managed checkout so recovery can be located without exposing machine paths.
    /// </summary>
    internal const string RelativePath = ".git/epic-worktree-removal";
    private const string Pending = "pending";
    private const string Committed = "committed";

    private string Root => Path.Join(checkout, RelativePath);

    /// <summary>
    /// Reports whether a managed write needs to reconcile a previous removal.
    /// </summary>
    internal bool Exists => WorkspacePath.Attributes(Root) is not null;

    /// <summary>
    /// Sets the registration aside for comparison without deleting its metadata.
    /// </summary>
    internal string Stage(string admin) => Move(admin, Path.Join(Root, Pending));

    /// <summary>
    /// Records that the staged registration matched its approved contents and can be discarded after interruption.
    /// </summary>
    internal void Commit(string staged) => Move(staged, Path.Join(Root, Committed));

    /// <summary>
    /// Restores an uncommitted registration without replacing an entry created by another Git process.
    /// </summary>
    internal void Restore(string staged)
    {
        if (WorkspacePath.Attributes(staged) is null)
        {
            return;
        }

        string worktrees = Path.Join(checkout, ".git", "worktrees");
        RequireSafe(worktrees);
        string destination = Path.Join(worktrees, Path.GetFileName(staged));
        try
        {
            if (WorkspacePath.Attributes(destination) is null)
            {
                Move(staged, worktrees);
            }
        }
        catch (IOException) when (WorkspacePath.Attributes(destination) is not null && WorkspacePath.Attributes(staged) is not null)
        {
            // Git can reclaim the name between the check and the move. Keep the unapproved copy pending.
        }
    }

    /// <summary>
    /// Restores unapproved removals and finishes approved cleanup under the checkout mutation lock.
    /// </summary>
    internal void Recover()
    {
        try
        {
            if (!Exists)
            {
                return;
            }

            bool restored = Reconcile(Pending, Restore);
            bool cleaned = Reconcile(Committed, WorkspaceCheckoutFiles.RemoveTree);
            if (restored && cleaned)
            {
                Directory.Delete(Root);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new WorkspaceWorktreeException($"Epic could not recover the worktree removal. Check {RelativePath} in the managed checkout and refresh.", error);
        }
    }

    private bool Reconcile(string phase, Action<string> reconcile)
    {
        string directory = Path.Join(Root, phase);
        RequireSafe(directory);
        if (!Directory.Exists(directory))
        {
            return true;
        }

        foreach (string entry in Directory.EnumerateFileSystemEntries(directory))
        {
            RequireSafe(entry);
            if (!Directory.Exists(entry))
            {
                throw new WorkspaceWorktreeException("The worktree removal record is invalid. Check the managed checkout's Git metadata.");
            }

            reconcile(entry);
        }

        if (Directory.EnumerateFileSystemEntries(directory).Any())
        {
            return false;
        }

        Directory.Delete(directory);
        return true;
    }

    private string Move(string source, string destinationDirectory)
    {
        string destination = Path.Join(destinationDirectory, Path.GetFileName(source));
        RequireSafe(source);
        RequireSafe(destination);
        Directory.CreateDirectory(destinationDirectory);
        Directory.Move(source, destination);
        return destination;
    }

    private void RequireSafe(string path)
    {
        if (!WorkspacePath.IsSafeDescendant(Path.Join(checkout, ".git"), path))
        {
            throw new WorkspaceWorktreeException("The worktree removal record is outside the managed Git directory or contains a filesystem link.");
        }
    }
}
