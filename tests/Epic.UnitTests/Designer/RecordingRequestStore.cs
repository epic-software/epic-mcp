using Epic.Designer;
using Epic.Requests;

namespace Epic.UnitTests.Designer;

/// <summary>
/// Stands in for the store of requests: runs the operation and names what it made, as the real store does inside its
/// write, or answers a repeat or a reused request ID without running it.
/// </summary>
internal sealed class RecordingRequestStore : IDesignerRequestStore
{
    /// <summary>
    /// Gets the request ID and the workspace of each run, in their order.
    /// </summary>
    internal List<(Guid RequestId, Guid WorkspaceId)> Runs { get; } = [];

    /// <summary>
    /// Gets the entry of each run, as the store would keep it, in their order.
    /// </summary>
    internal List<RequestEntry> Entries { get; } = [];

    /// <summary>
    /// Gets or sets whether the request ID is kept for another request.
    /// </summary>
    internal bool Reused { get; set; }

    /// <summary>
    /// Gets or sets what an earlier send of the request made, for a repeat, or <see langword="null"/> for a new request.
    /// </summary>
    internal RequestMade? Repeat { get; set; }

    public async Task<DesignerRequestWrite<T>> RunAsync<T>(RequestEntry request, RequestBudget budget, Guid workspaceId,
        Func<CancellationToken, Task<T>> operation, Func<T, RequestMade> made, CancellationToken cancellationToken)
    {
        Runs.Add((request.RequestId, workspaceId));
        Entries.Add(request);
        if (Reused)
        {
            return new DesignerRequestWrite<T>.Reused();
        }

        if (Repeat is { } kept)
        {
            return new DesignerRequestWrite<T>.Committed(kept, true, default);
        }

        T value = await operation(cancellationToken);
        return new DesignerRequestWrite<T>.Committed(made(value), false, value);
    }
}
