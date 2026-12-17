namespace Epic.Backlog.Data.EntityFramework;

/// <summary>
/// The replayed plan of one backlog after the revision with the same sequence. Rows are only inserted, never changed.
/// </summary>
public sealed record BacklogSnapshot(Guid WorkspaceId, Guid BacklogId, long Sequence, string Payload);
