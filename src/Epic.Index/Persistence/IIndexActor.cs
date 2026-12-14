namespace Epic.Index;

/// <summary>
/// Names the account on whose behalf the running operation writes to the indexes.
/// </summary>
/// <remarks>
/// The process that composes the use cases registers an implementation among its services when it knows who is
/// calling, and the use cases then take it. The storage keeps the account on the rows that a write adds, so a reader
/// can later tell who made them. Without a registration no account is kept.
/// </remarks>
public interface IIndexActor
{
    /// <summary>
    /// The account that makes the write, or null when the host knows none.
    /// </summary>
    string? Current { get; }
}
