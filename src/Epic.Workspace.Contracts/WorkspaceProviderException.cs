namespace Epic.Workspace.Contracts;

/// <summary>
/// Tells why a read through a provider connection gave no result.
/// </summary>
public enum WorkspaceProviderFailure
{
    /// <summary>
    /// The request cannot be served as written: an unsupported endpoint, a malformed locator, or a path
    /// that names no regular file.
    /// </summary>
    InvalidRequest,

    /// <summary>
    /// The content does not exist, or this connection may not see it. The two are not told apart.
    /// </summary>
    NotFound,

    /// <summary>
    /// The provider could not answer or refused the approved credential. The content may exist.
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
/// <remarks>The message is safe to show to the caller. It holds no credential and no response body.</remarks>
public sealed class WorkspaceProviderException : Exception
{
    private WorkspaceProviderException(WorkspaceProviderFailure failure, string message, Exception? innerException)
        : base(message, innerException) => Failure = failure;

    /// <summary>
    /// The kind of failure, which decides whether a caller corrects the request, treats the content as
    /// hidden, or tries again later.
    /// </summary>
    public WorkspaceProviderFailure Failure { get; }

    /// <summary>
    /// Reports a request that cannot be served as written.
    /// </summary>
    public static WorkspaceProviderException Invalid(string message) => new(WorkspaceProviderFailure.InvalidRequest, message, null);

    /// <summary>
    /// Reports content that does not exist or that the connection may not see.
    /// </summary>
    public static WorkspaceProviderException NotFound(string message) => new(WorkspaceProviderFailure.NotFound, message, null);

    /// <summary>
    /// Reports a provider that could not answer.
    /// </summary>
    /// <param name="message">The text a caller may see.</param>
    /// <param name="innerException">The transport or format failure behind the report, when there is one.</param>
    public static WorkspaceProviderException Unavailable(string message, Exception? innerException = null) =>
        new(WorkspaceProviderFailure.Unavailable, message, innerException);

    /// <summary>
    /// Reports an invalid provider response with a reason safe to show to the caller.
    /// </summary>
    public static WorkspaceProviderException InvalidMetadata(string message, Exception? innerException = null) =>
        new(WorkspaceProviderFailure.InvalidMetadata, message, innerException);
}
