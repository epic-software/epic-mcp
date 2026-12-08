using Epic.Workspace;
using Epic.Workspace.Domain;

namespace Epic.Infra.Git;

/// <summary>
/// Creates and inspects workspace layouts in the filesystem of the Epic host.
/// </summary>
/// <remarks>
/// Every path comes from a <see cref="WorkspaceLayout"/>, so it passed the folder rule before the
/// filesystem is touched: no UNC, WebDAV or device location is opened. A drive letter can refer to an
/// operator-mapped drive. Instances hold no state and are safe for concurrent calls.
/// </remarks>
public sealed class WorkspaceFolderFiles : IWorkspaceFolderFiles
{
    /// <inheritdoc/>
    public bool HasLayout(WorkspaceLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);
        return HasSafePaths(layout) && Directory.Exists(layout.ReposPath()) && Directory.Exists(layout.WorktreesPath());
    }

    /// <inheritdoc/>
    public void EnsureLayout(WorkspaceLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);
        if (!HasSafePaths(layout))
        {
            throw new WorkspaceSetupException("Choose a workspace folder with an accessible path free of filesystem links, junctions and cloud placeholders. Check its repos and worktrees folders too.");
        }

        try
        {
            // Only the last segment is created, so a mistyped path cannot grow a new tree of folders.
            if (!Directory.Exists(layout.Folder))
            {
                if (!Directory.Exists(Path.GetDirectoryName(layout.Folder)))
                {
                    throw new WorkspaceSetupException("The parent of this folder does not exist. Create it first, or choose a folder that exists.");
                }

                Directory.CreateDirectory(layout.Folder);
            }

            Directory.CreateDirectory(layout.ReposPath());
            Directory.CreateDirectory(layout.WorktreesPath());
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            throw new WorkspaceSetupException("Epic could not create the workspace folder. Check the path and that you may write there.");
        }
    }

    private static bool HasSafePaths(WorkspaceLayout layout) =>
        WorkspacePath.IsSafeDescendant(layout.Folder, layout.ReposPath())
        && WorkspacePath.IsSafeDescendant(layout.Folder, layout.WorktreesPath());
}
