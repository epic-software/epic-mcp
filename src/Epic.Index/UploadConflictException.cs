using Epic.Index.Domain;

namespace Epic.Index;

/// <summary>
/// Rejects an upload after checking that the exact request has no committed replay.
/// </summary>
/// <remarks>
/// Raise this only when the upload store has checked its receipt or revision under the writer lock.
/// A preflight refusal cannot tell the caller whether an earlier send committed.
/// </remarks>
/// <param name="message">Caller-readable reason the upload cannot proceed.</param>
public sealed class UploadConflictException(string message) : IndexConflictException(message);
