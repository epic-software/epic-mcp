namespace Epic.Workspace.Contracts;

/// <summary>
/// Tells why a provider was unavailable, so a caller can act on the cause without reading a message.
/// </summary>
/// <remarks>
/// A caller handles a value it does not know as <see cref="Unspecified"/>.
/// </remarks>
public enum WorkspaceProviderUnavailableReason
{
    /// <summary>
    /// Nothing more is known. Every failure that is not <see cref="WorkspaceProviderFailure.Unavailable"/>
    /// has this value. So has an unavailable provider that fits no other value, such as an answer that names
    /// another commit, a list that did not complete or a credential that is not admitted for the connection.
    /// For an unavailable provider it means that the read failed for a reason the reader cannot name. That is no
    /// refusal of the credential, so a caller retires nothing on it, and nothing says that trying again will pass.
    /// </summary>
    Unspecified = 0,

    /// <summary>
    /// The provider limits the reads of this credential or address. The credential itself is still good.
    /// </summary>
    RateLimited,

    /// <summary>
    /// The provider did not accept the credential of the connection: it answered a request that carried a token
    /// with 401 or, on Azure DevOps, with its sign-in. The connection needs another credential.
    /// </summary>
    CredentialRefused,

    /// <summary>
    /// The provider knows the credential and refuses this read with it: it answered 403 to a request that
    /// carried a token, and the answer is no rate limit. Another read with the same credential may succeed.
    /// </summary>
    PermissionDenied,

    /// <summary>
    /// The provider did not answer, or answered with a failure of its own: a transport fault, a deadline, a body
    /// that cannot be decoded, a 408 or any status from 500 to 599. The same read may succeed later.
    /// </summary>
    Outage,

    /// <summary>
    /// The answer was larger than the read accepts. Trying again does not help.
    /// </summary>
    ResponseTooLarge,

    /// <summary>
    /// The provider states that the repository is disabled, so it serves no code. The credential is not at fault
    /// and a caller retires nothing on it. Trying again does not help until the repository is enabled again.
    /// </summary>
    RepositoryDisabled
}
