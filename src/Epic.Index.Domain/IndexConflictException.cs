namespace Epic.Index.Domain;

/// <summary>
/// Signals that a request conflicts with retained Index state, for example a reused identifier or a stale revision.
/// </summary>
/// <remarks>
/// Raised by the aggregates and by storage adapters for business conflicts the caller can resolve by
/// reloading or choosing another identifier. It is never raised for programming errors, so adapters that
/// present it to callers can keep <see cref="InvalidOperationException"/> as an internal fault.
/// </remarks>
/// <param name="message">Caller-readable explanation of the conflict.</param>
/// <param name="member">
/// The input member that conflicts, or null. It is given where one request can conflict in more than one way, so a
/// caller that does not pass on the message can still tell the conflicts apart.
/// </param>
public class IndexConflictException(string message, string? member = null) : Exception(message)
{
    /// <summary>
    /// Names the input member that conflicts, when the operation tells its conflicts apart.
    /// </summary>
    public string? Member { get; } = member;
}
