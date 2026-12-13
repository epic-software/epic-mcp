namespace Epic.Index;

/// <summary>
/// One page of the workspaces and indexes available for navigation, as an API over the Index operations answers it.
/// </summary>
/// <param name="Workspaces">The workspaces of this page.</param>
/// <param name="Indexes">The indexes of this page.</param>
/// <param name="Next">The cursor of the page that follows, or <see langword="null"/> when no entry follows.</param>
public sealed record IndexCatalogPage(IReadOnlyList<IndexWorkspace> Workspaces, IReadOnlyList<IndexEntry> Indexes, string? Next = null);
