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
public sealed class IndexConflictException(string message) : Exception(message);
