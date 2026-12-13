namespace Epic.Requests;

/// <summary>
/// Says in one fixed word what a caller does after a refusal, so that a program does not have to read the sentence
/// beside it.
/// </summary>
/// <remarks>
/// The set is closed. Each refusal code has exactly one class, and <see cref="RequestCodeExtensions.Retry"/> holds that table.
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
