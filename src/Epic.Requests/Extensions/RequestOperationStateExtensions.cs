namespace Epic.Requests;

/// <summary>
/// Extends <see cref="RequestOperationState"/> with the name of each state of an operation.
/// </summary>
public static class RequestOperationStateExtensions
{
    /// <summary>
    /// Gets the name of a state as a receipt carries it.
    /// </summary>
    /// <param name="state">The state.</param>
    /// <returns>The name in lower snake case, such as <c>input_required</c>.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="state"/> is not a known state.</exception>
    public static string Name(this RequestOperationState state) => state switch
    {
        RequestOperationState.Working => "working",
        RequestOperationState.InputRequired => "input_required",
        RequestOperationState.Completed => "completed",
        RequestOperationState.Cancelled => "cancelled",
        RequestOperationState.Failed => "failed",
        _ => throw new ArgumentOutOfRangeException(nameof(state))
    };
}
