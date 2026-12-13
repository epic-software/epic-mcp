namespace Epic.Infra.Hosted.Http;

/// <summary>
/// Why a request to the host produced no answer that local Epic can use.
/// </summary>
public enum HostUnavailableReason
{
    /// <summary>No connection to the host was made, also not within the time that one gets, so the request did not leave.</summary>
    NoConnection,

    /// <summary>The connection failed after the request may have left.</summary>
    NoAnswer,

    /// <summary>The host did not answer within the time a request gets.</summary>
    TimedOut,

    /// <summary>
    /// The host answered with a redirect. Local Epic follows none, so it does not learn whether the host carried the
    /// request out.
    /// </summary>
    Redirected,

    /// <summary>The answer is larger than the request allows.</summary>
    AnswerTooLarge,

    /// <summary>The authorization server of the host could not renew the sign-in, so the request was not sent.</summary>
    SignInUnavailable,

    /// <summary>
    /// The sign-in kept on this PC could not be read or changed now, for example because another program has its file
    /// open, so the request was not sent.
    /// </summary>
    KeptSignInUnavailable,

    /// <summary>
    /// The person signed in again on this PC after the request was started, perhaps as somebody else, and the request
    /// needed a renewed token: before it was sent, or after the host refused the token that it was sent with. It was not
    /// sent as the new sign-in, so the host carried nothing out.
    /// </summary>
    SignInChanged
}

/// <summary>
/// Reports that a request to the host produced no usable answer. The message holds nothing of an answer and nothing of
/// a token, and neither does the failure behind it.
/// </summary>
public sealed class HostUnavailableException : Exception
{
    /// <summary>
    /// Creates the report.
    /// </summary>
    /// <param name="reason">Why there is no usable answer.</param>
    /// <param name="innerException">The failure behind it, if any.</param>
    public HostUnavailableException(HostUnavailableReason reason, Exception? innerException = null)
        : base(Describe(reason), innerException) => Reason = reason;

    /// <summary>
    /// Gets why there is no usable answer.
    /// </summary>
    public HostUnavailableReason Reason { get; }

    /// <summary>
    /// Gets whether the host may have carried the request out. After a write, a caller then does not know whether
    /// anything was stored.
    /// </summary>
    /// <remarks>
    /// A redirect is among these. The request reached the host, and a redirect does not say what the host did with
    /// it: with 303 a host names the place of the result of a write that it carried out. Local Epic does not follow
    /// the redirect to find out.
    /// </remarks>
    public bool RequestMayHaveArrived => Reason is HostUnavailableReason.NoAnswer or HostUnavailableReason.TimedOut
        or HostUnavailableReason.Redirected or HostUnavailableReason.AnswerTooLarge;

    /// <summary>
    /// Gets whether sending the same request again at once can succeed, as after a connection that the other side had
    /// already closed.
    /// </summary>
    internal bool IsTransient => Reason is HostUnavailableReason.NoConnection or HostUnavailableReason.NoAnswer;

    private static string Describe(HostUnavailableReason reason) => reason switch
    {
        HostUnavailableReason.NoConnection => "No connection to the host could be made.",
        HostUnavailableReason.NoAnswer => "The connection to the host failed before its answer arrived.",
        HostUnavailableReason.TimedOut => "The host did not answer in time.",
        HostUnavailableReason.Redirected => "The host answered with a redirect, which local Epic does not follow.",
        HostUnavailableReason.AnswerTooLarge => "The answer of the host is larger than local Epic accepts.",
        HostUnavailableReason.SignInUnavailable => "The sign-in for the host could not be renewed now, so nothing was sent to the host.",
        HostUnavailableReason.KeptSignInUnavailable =>
            "The sign-in kept on this PC could not be read or changed now, often because another program has its file open, so nothing was sent to the host.",
        HostUnavailableReason.SignInChanged =>
            "This request was started with the sign-in that was kept on this PC then, and a new sign-in has replaced it since. The request was "
            + "not sent as the new sign-in, so the host carried nothing out. Send it again to use the new sign-in.",
        _ => throw new ArgumentOutOfRangeException(nameof(reason))
    };
}
