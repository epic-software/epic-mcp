using ModelContextProtocol;

namespace Epic.Modules.Index.Launch;

/// <summary>
/// Takes the progress of a list read that no request of a client waits for.
/// </summary>
/// <remarks>
/// A tool reports the pages of a list to the request that called it. The reads of a launch are made for the view and
/// not for a request of their own, so there is nobody to tell how far a list has come.
/// </remarks>
internal sealed class UnreportedProgress : IProgress<ProgressNotificationValue>
{
    /// <summary>
    /// Gets the one instance. It holds no state.
    /// </summary>
    internal static UnreportedProgress Instance { get; } = new();

    /// <inheritdoc/>
    public void Report(ProgressNotificationValue value)
    {
    }
}
