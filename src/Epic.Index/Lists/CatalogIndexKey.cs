namespace Epic.Index.Lists;

/// <summary>
/// The key of an index among the indexes of every workspace: its workspace and its short key.
/// </summary>
/// <param name="WorkspaceId">The workspace that owns the index.</param>
/// <param name="ShortKey">The workspace-relative key of the index.</param>
public readonly record struct CatalogIndexKey(Guid WorkspaceId, string ShortKey);
