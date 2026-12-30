namespace Epic.Workspace.Contracts;

/// <summary>
/// Describes one entry of a folder of a hosted repository, without its content.
/// </summary>
/// <param name="Path">
/// The forward-slash path of the entry from the root of the repository. It lies below the folder that was read
/// and has no empty, <c>.</c> or <c>..</c> segment. A name is the text of the provider and may hold any other
/// character Git allows in a file name, a backslash and a control character included. A folder with such a
/// name is not read on its own: its entries come with a read of every level of a folder above it.
/// </param>
/// <param name="Kind">What the entry is.</param>
/// <param name="ObjectId">
/// The full Git object ID of the entry, in lowercase. For a submodule it is the commit the submodule is pinned to.
/// </param>
/// <param name="Size">
/// The size of a file in bytes, or null when the provider does not state it. GitHub states it for a file and
/// for a symbolic link. Azure DevOps states none.
/// </param>
public sealed record HostedTreeEntry(string Path, HostedTreeEntryKind Kind, string ObjectId, long? Size);
