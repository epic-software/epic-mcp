namespace Epic.Index;

/// <summary>
/// Identifies the cause of one failed storage request so a transfer can describe it in the context of earlier steps.
/// </summary>
public enum IndexStorageFailureReason
{
    /// <summary>
    /// The storage did not identify a cause that applies to the whole transfer.
    /// </summary>
    Unspecified,

    /// <summary>
    /// The storage could not reach the host.
    /// </summary>
    HostUnreachable,

    /// <summary>
    /// The storage could not read or renew the sign-in.
    /// </summary>
    SignInUnavailable,

    /// <summary>
    /// The sign-in changed during the operation.
    /// </summary>
    SignInChanged
}
