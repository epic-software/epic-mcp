namespace Epic.Backlog.Data.EntityFramework;

/// <summary>
/// The changes to one backlog since its parent snapshot, up to the revision with the same sequence.
/// Rows are only inserted, never changed.
/// </summary>
public sealed record BacklogSnapshot(Guid WorkspaceId, Guid BacklogId, long Sequence, string Payload);
