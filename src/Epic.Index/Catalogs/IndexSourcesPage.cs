namespace Epic.Index;

/// <summary>
/// One page of the folders and documents of an index, as an API over the Index operations answers it.
/// </summary>
/// <param name="Folders">The folders of this page.</param>
/// <param name="Documents">The documents of this page.</param>
/// <param name="Next">The cursor of the page that follows, or <see langword="null"/> when no entry follows.</param>
public sealed record IndexSourcesPage(IReadOnlyList<IndexFolder> Folders, IReadOnlyList<IndexDocument> Documents, string? Next = null);
