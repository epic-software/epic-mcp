namespace Epic.Requests;

/// <summary>
/// Says in one fixed word what a caller does after a refusal, so that a program does not have to read the sentence
/// beside it.
/// </summary>
/// <remarks>
/// The set is closed. Each refusal code has exactly one class, and <see cref="RequestCodes.Retry"/> holds that table.
/// </remarks>
public enum RequestRetry
{
    /// <summary>
    /// Change the request, then send it.
    /// </summary>
    FixRequest,

    /// <summary>
    /// Read the current state, then send a new request.
    /// </summary>
    Refresh,

    /// <summary>
    /// Send the same request later.
    /// </summary>
    Wait,

    /// <summary>
    /// Send the same request again now, with the same request ID. That settles what happened.
    /// </summary>
    SameRequest,

    /// <summary>
    /// Do nothing until someone gave the permission.
    /// </summary>
    AfterPermission,

    /// <summary>
    /// Do not send it again unasked.
    /// </summary>
    NoRetry
}

/// <summary>
/// Holds the name of each retry class.
/// </summary>
public static class RequestRetries
{
    /// <summary>
    /// Gets the name of a retry class as a receipt carries it.
    /// </summary>
    /// <param name="retry">The retry class.</param>
    /// <returns>The name in lower snake case, such as <c>fix_request</c>.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="retry"/> is not a member of the set.</exception>
    public static string Name(this RequestRetry retry) => retry switch
    {
        RequestRetry.FixRequest => "fix_request",
        RequestRetry.Refresh => "refresh",
        RequestRetry.Wait => "wait",
        RequestRetry.SameRequest => "same_request",
        RequestRetry.AfterPermission => "after_permission",
        RequestRetry.NoRetry => "no_retry",
        _ => throw new ArgumentOutOfRangeException(nameof(retry))
    };
}
