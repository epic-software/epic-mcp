namespace Epic.Workspace.Contracts;

/// <summary>
/// Tells why a read through a provider connection gave no result.
/// </summary>
public enum WorkspaceProviderFailure
{
    /// <summary>
    /// The request cannot be served as written: an unsupported endpoint, a malformed locator, a bound outside
    /// its range, or a path that names something other than the read asks for, such as a folder where a file is read.
    /// </summary>
    InvalidRequest,

    /// <summary>
    /// The content does not exist, or this connection may not see it. The two are not told apart.
    /// </summary>
    NotFound,

    /// <summary>
    /// The provider could not answer or refused the approved credential. The content may exist.
    /// <see cref="WorkspaceProviderException.Reason"/> tells the causes apart, and
    /// <see cref="WorkspaceProviderException.RetryAfter"/> holds the wait the provider stated.
    /// </summary>
    Unavailable,

    /// <summary>
    /// A successful response did not contain usable provider metadata.
    /// </summary>
    InvalidMetadata
}

/// <summary>
/// Reports a failed read through a provider connection of a workspace.
/// </summary>
/// <remarks>
/// The message is safe to show to the caller. It holds no credential and no response body. A caller decides by
/// <see cref="Failure"/>, and for an unavailable provider by <see cref="Reason"/> and <see cref="RetryAfter"/>.
/// It does not read the message for either.
/// </remarks>
public sealed class WorkspaceProviderException : Exception
{
    private WorkspaceProviderException(WorkspaceProviderFailure failure, string message, Exception? innerException,
        WorkspaceProviderUnavailableReason reason = WorkspaceProviderUnavailableReason.Unspecified, TimeSpan? retryAfter = null)
        : base(message, innerException)
    {
        Failure = failure;
        Reason = reason;

        // A wait is often computed against a clock, so one that has just passed comes in below zero.
        RetryAfter = retryAfter < TimeSpan.Zero ? TimeSpan.Zero : retryAfter;
    }

    /// <summary>
    /// The kind of failure, which decides whether a caller corrects the request, treats the content as
    /// hidden, or tries again later.
    /// </summary>
    public WorkspaceProviderFailure Failure { get; }

    /// <summary>
    /// Why the provider was unavailable. <see cref="WorkspaceProviderUnavailableReason.Unspecified"/> for every
    /// other failure, and when nothing more is known.
    /// </summary>
    public WorkspaceProviderUnavailableReason Reason { get; }

    /// <summary>
    /// The wait the provider stated before the next read, or null when it stated none. It is never negative.
    /// </summary>
    /// <remarks>
    /// The value has no upper bound, so a caller that waits on it bounds it first. For a limit that GitHub shows
    /// in its status or in a <c>Retry-After</c> header that cannot be read it is one minute, the minimum that
    /// GitHub documents, which the answer itself did not state. For a limit that only the message names it is null.
    /// </remarks>
    public TimeSpan? RetryAfter { get; }

    /// <summary>
    /// Reports a request that cannot be served as written.
    /// </summary>
    public static WorkspaceProviderException Invalid(string message) => new(WorkspaceProviderFailure.InvalidRequest, message, null);

    /// <summary>
    /// Reports content that does not exist or that the connection may not see.
    /// </summary>
    public static WorkspaceProviderException NotFound(string message) => new(WorkspaceProviderFailure.NotFound, message, null);

    /// <summary>
    /// Reports a provider that could not answer, without a reason. Use one of the factories that state a reason
    /// when it is known.
    /// </summary>
    /// <param name="message">The text a caller may see.</param>
    /// <param name="innerException">The transport or format failure behind the report, when there is one.</param>
    public static WorkspaceProviderException Unavailable(string message, Exception? innerException = null) =>
        new(WorkspaceProviderFailure.Unavailable, message, innerException);

    /// <summary>
    /// Reports a provider that limits the reads of this credential or address.
    /// </summary>
    /// <param name="message">The text a caller may see.</param>
    /// <param name="retryAfter">The wait the provider stated, or null when it stated none. A negative wait counts as zero.</param>
    public static WorkspaceProviderException RateLimited(string message, TimeSpan? retryAfter) =>
        new(WorkspaceProviderFailure.Unavailable, message, null, WorkspaceProviderUnavailableReason.RateLimited, retryAfter);

    /// <summary>
    /// Reports a provider that did not accept the credential of the connection.
    /// </summary>
    /// <param name="message">The text a caller may see.</param>
    public static WorkspaceProviderException CredentialRefused(string message) =>
        new(WorkspaceProviderFailure.Unavailable, message, null, WorkspaceProviderUnavailableReason.CredentialRefused);

    /// <summary>
    /// Reports a provider that knows the credential of the connection and refuses this read with it.
    /// </summary>
    /// <param name="message">The text a caller may see.</param>
    public static WorkspaceProviderException PermissionDenied(string message) =>
        new(WorkspaceProviderFailure.Unavailable, message, null, WorkspaceProviderUnavailableReason.PermissionDenied);

    /// <summary>
    /// Reports a provider that did not answer or answered with a failure of its own that may pass.
    /// </summary>
    /// <param name="message">The text a caller may see.</param>
    /// <param name="retryAfter">The wait the provider stated, or null when it stated none. A negative wait counts as zero.</param>
    /// <param name="innerException">The transport failure behind the report, when there is one.</param>
    public static WorkspaceProviderException Outage(string message, TimeSpan? retryAfter = null, Exception? innerException = null) =>
        new(WorkspaceProviderFailure.Unavailable, message, innerException, WorkspaceProviderUnavailableReason.Outage, retryAfter);

    /// <summary>
    /// Reports an answer that is larger than the read accepts.
    /// </summary>
    /// <param name="message">The text a caller may see.</param>
    public static WorkspaceProviderException ResponseTooLarge(string message) =>
        new(WorkspaceProviderFailure.Unavailable, message, null, WorkspaceProviderUnavailableReason.ResponseTooLarge);

    /// <summary>
    /// Reports a repository that the provider states is disabled, so its code cannot be read.
    /// </summary>
    /// <param name="message">The text a caller may see.</param>
    public static WorkspaceProviderException RepositoryDisabled(string message) =>
        new(WorkspaceProviderFailure.Unavailable, message, null, WorkspaceProviderUnavailableReason.RepositoryDisabled);

    /// <summary>
    /// Reports an invalid provider response with a reason safe to show to the caller.
    /// </summary>
    public static WorkspaceProviderException InvalidMetadata(string message, Exception? innerException = null) =>
        new(WorkspaceProviderFailure.InvalidMetadata, message, innerException);
}
