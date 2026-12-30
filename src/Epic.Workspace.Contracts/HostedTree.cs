namespace Epic.Workspace.Contracts;

/// <summary>
/// Holds the entries of one folder of a hosted repository at a pinned commit.
/// </summary>
/// <param name="Entries">The entries below the folder, each once, in the order of the provider.</param>
/// <param name="IsComplete">
/// False when the provider cut the entries short, so <paramref name="Entries"/> holds a part of them. GitHub
/// does so for a very large tree. A tree that was read with every level can then be read folder by folder, one
/// level at a time.
/// </param>
public sealed record HostedTree(HostedTreeEntry[] Entries, bool IsComplete);
