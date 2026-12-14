namespace Epic.Index;

/// <summary>
/// Names whose data one unit of work may read and change, and on whose behalf it writes.
/// </summary>
/// <remarks>
/// Every query of a unit is bound to this scope by the storage, so a use case cannot reach another workspace by
/// forgetting a filter.
/// </remarks>
/// <param name="WorkspaceId">The workspace that the caller names. The storage decides whether it serves it.</param>
/// <param name="Actor">
/// The account that makes the writes of the unit, kept on the rows it adds, or null when the host knows none.
/// </param>
public readonly record struct IndexScope(Guid WorkspaceId, string? Actor = null);
