namespace Epic.Requests;

/// <summary>
/// Extends <see cref="RequestRetry"/> with the name of each retry class.
/// </summary>
public static class RequestRetryExtensions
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
