namespace Epic.Workspace.Contracts;

/// <summary>
/// Tells what an entry of a hosted repository folder is.
/// </summary>
public enum HostedTreeEntryKind
{
    /// <summary>
    /// A file with content of its own, executable or not.
    /// </summary>
    File,

    /// <summary>
    /// A folder.
    /// </summary>
    Folder,

    /// <summary>
    /// A symbolic link. Its content is the path it points to.
    /// </summary>
    SymbolicLink,

    /// <summary>
    /// A commit of another repository, pinned as a submodule.
    /// </summary>
    Submodule
}
