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
