namespace Epic.Reviews.Contracts.PullRequests;

/// <summary>
/// Reports an unavailable pull request without exposing provider credentials.
/// </summary>
public sealed class PullRequestAccessException(
    string message,
    PullRequestFailureKind kind = PullRequestFailureKind.Unavailable,
    Exception? innerException = null) : Exception(message, innerException)
{
    /// <summary>
    /// Allows callers to choose recovery without inspecting provider messages.
    /// </summary>
    public PullRequestFailureKind Kind { get; } = kind;

    /// <summary>
    /// Says whether the provider may have applied the write that this failure ended.
    /// </summary>
    /// <value>
    /// <see langword="true"/> when a write was sent and nothing says whether the provider applied it: no answer
    /// came back, the provider failed while handling it, or its answer cannot be used.
    /// <see langword="false"/> for a read, for a write that was never sent and for a write the provider refused.
    /// </value>
    /// <remarks>
    /// <see cref="Kind"/> does not carry this fact: an unavailable resource can be a refusal or a lost answer.
    /// Whoever throws after sending a write sets it. A caller that repeats a write after such a failure risks a
    /// second write.
    /// </remarks>
    public bool WriteMayHaveCompleted { get; init; }
}

/// <summary>
/// Keeps recovery decisions independent of HTTP status codes and provider exception types.
/// </summary>
public enum PullRequestFailureKind
{
    /// <summary>Preserves resource hiding and transient availability failures.</summary>
    Unavailable,
    /// <summary>Allows the host to request credentials without exposing their value.</summary>
    MissingCredentials,
    /// <summary>Distinguishes rejected credentials from missing resource access.</summary>
    Authentication,
    /// <summary>Identifies insufficient permissions.</summary>
    Permission,
    /// <summary>Prevents immediate retries under provider throttling.</summary>
    RateLimit,
    /// <summary>Identifies invalid input without including a raw provider response.</summary>
    Validation,
    /// <summary>Prevents mutations of another repository, PR or thread.</summary>
    IdentityMismatch,
    /// <summary>Requires a fresh observation before another attempt.</summary>
    StaleRevision,
    /// <summary>Distinguishes incomplete evidence from an empty result.</summary>
    IncompleteDetail,
    /// <summary>Prevents simulated success when native behavior is unavailable.</summary>
    UnsupportedOperation,
    /// <summary>Rejects malformed provider data without leaking the response body.</summary>
    InvalidResponse
}
