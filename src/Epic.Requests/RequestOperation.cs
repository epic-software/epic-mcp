namespace Epic.Requests;

/// <summary>
/// States how a request of a type completes.
/// </summary>
/// <remarks>
/// Every typed write passes the same steps. What differs is the end: a request that completes in one commit gets a
/// final receipt, and a request that completes as an operation is stored and accepted, and finishes later.
/// </remarks>
public enum RequestCompletion
{
    /// <summary>
    /// One store operation that commits once. All of the request applies or none of it does, and the receipt is final.
    /// </summary>
    InOneCommit,

    /// <summary>
    /// The request is stored and accepted, and finishes later. The receipt names the operation and its state.
    /// </summary>
    AsOperation
}

/// <summary>
/// The state of an operation that a request started. The states are those of the MCP Tasks extension.
/// </summary>
public enum RequestOperationState
{
    /// <summary>
    /// The operation is running.
    /// </summary>
    Working,

    /// <summary>
    /// The operation waits for input before it can go on.
    /// </summary>
    InputRequired,

    /// <summary>
    /// The operation finished.
    /// </summary>
    Completed,

    /// <summary>
    /// The operation was cancelled.
    /// </summary>
    Cancelled,

    /// <summary>
    /// The operation failed.
    /// </summary>
    Failed
}

/// <summary>
/// Names the operation that an accepted request started, and its state when the receipt was written.
/// </summary>
/// <param name="Id">ID of the operation, which a caller asks for its state by.</param>
/// <param name="State">The state of the operation.</param>
public sealed record RequestOperation(string Id, RequestOperationState State);

/// <summary>
/// Holds the name of each state of an operation.
/// </summary>
public static class RequestOperationStates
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
