using Epic.Workspace.Contracts;

namespace Epic.Infra.Git;

/// <summary>
/// Records a stale registration's original name and approval state by atomically moving it between Git metadata directories.
/// </summary>
internal sealed class GitWorktreeRemovalJournal(string checkout)
{
    private const string JournalName = "epic-worktree-removal";
    private const string Pending = "pending";
    private const string Committed = "committed";

    private string Root => Path.Join(checkout, ".git", JournalName);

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
        if (WorkspacePath.Attributes(staged) is not null)
        {
            Move(staged, Path.Join(checkout, ".git", "worktrees"));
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

            Reconcile(Pending, Restore);
            Reconcile(Committed, WorkspaceCheckoutFiles.RemoveTree);
            Directory.Delete(Root);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new WorkspaceWorktreeException("Epic could not recover the worktree removal. Refresh after checking the managed checkout's Git metadata.", error);
        }
    }

    private void Reconcile(string phase, Action<string> reconcile)
    {
        string directory = Path.Join(Root, phase);
        RequireSafe(directory);
        if (!Directory.Exists(directory))
        {
            return;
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

        Directory.Delete(directory);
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
