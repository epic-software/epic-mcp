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
    private readonly Func<string, DirectoryIdentity> _readDirectory;

    /// <summary>
    /// Reads directory identity from the host filesystem.
    /// </summary>
    public WorkspaceFolderFiles() : this(DirectoryIdentity.Read) { }

    internal WorkspaceFolderFiles(Func<string, DirectoryIdentity> readDirectory) => _readDirectory = readDirectory;

    /// <inheritdoc/>
    public bool HasLayout(WorkspaceLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);
        return HasSafePaths(layout) && Directory.Exists(layout.ReposPath()) && Directory.Exists(layout.WorktreesPath());
    }

    /// <inheritdoc/>
    public bool TryEnsureLayout(WorkspaceLayout layout, IReadOnlyList<string> reservedFolders, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(reservedFolders);
        if (!HasSafePaths(layout))
        {
            throw new WorkspaceSetupException("Choose a workspace folder with an accessible path free of filesystem links, junctions and cloud placeholders. Check its repos and worktrees folders too.");
        }

        try
        {
            FolderTopology candidate = ReadTopology(layout, cancellationToken);
            if (Overlaps(candidate, reservedFolders, cancellationToken))
            {
                return false;
            }

            if (candidate.Root is null)
            {
                if (!Directory.Exists(Path.GetDirectoryName(layout.Folder)))
                {
                    throw new WorkspaceSetupException("The parent of this folder does not exist. Create it first, or choose a folder that exists.");
                }

                Directory.CreateDirectory(layout.Folder);
                // A missing root gains an identity when it is created, including under another spelling on APFS.
                candidate = ReadTopology(layout, cancellationToken);
                if (candidate.Root is null || Overlaps(candidate, reservedFolders, cancellationToken))
                {
                    return false;
                }
            }

            Directory.CreateDirectory(layout.ReposPath());
            Directory.CreateDirectory(layout.WorktreesPath());
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            throw new WorkspaceSetupException("Epic could not create the workspace folder. Check the path and that you may write there.");
        }
    }

    private bool Overlaps(FolderTopology candidate, IReadOnlyList<string> reservedFolders, CancellationToken cancellationToken)
    {
        foreach (string folder in reservedFolders)
        {
            WorkspaceLayout other = WorkspaceLayout.TryCreate(folder)
                ?? throw new WorkspaceSetupException("Epic could not verify that this folder is separate from other workspace folders.");
            if (candidate.Overlaps(ReadTopology(other, cancellationToken)))
            {
                return true;
            }
        }

        return false;
    }

    private FolderTopology ReadTopology(WorkspaceLayout layout, CancellationToken cancellationToken)
    {
        DirectoryIdentity? root = null;
        var ancestors = new HashSet<DirectoryIdentity>();
        for (string? path = layout.Folder; path is not null; path = Path.GetDirectoryName(path))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (WorkspacePath.Attributes(path) is not { } attributes)
            {
                continue;
            }

            if ((attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != FileAttributes.Directory)
            {
                throw new WorkspaceSetupException("Epic could not verify that this folder is separate from other workspace folders.");
            }

            DirectoryIdentity identity = _readDirectory(path);
            if (path == layout.Folder)
            {
                root = identity;
            }
            else
            {
                ancestors.Add(identity);
            }
        }

        return new(root, ancestors);
    }

    private sealed record FolderTopology(DirectoryIdentity? Root, HashSet<DirectoryIdentity> Ancestors)
    {
        internal bool Overlaps(FolderTopology other) =>
            Root is { } root && (root == other.Root || other.Ancestors.Contains(root))
            || other.Root is { } otherRoot && Ancestors.Contains(otherRoot);
    }

    private static bool HasSafePaths(WorkspaceLayout layout) =>
        WorkspacePath.IsSafeDescendant(layout.Folder, layout.ReposPath())
        && WorkspacePath.IsSafeDescendant(layout.Folder, layout.WorktreesPath());
}
