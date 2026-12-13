namespace Epic.Index;

/// <summary>
/// Gives synchronous work the shape of an asynchronous operation.
/// </summary>
internal static class SynchronousWork
{
    /// <summary>
    /// Runs the work at once and returns its result, its failure or its cancellation through the task, so that a caller
    /// meets all three where it awaits.
    /// </summary>
    /// <typeparam name="T">The result of the work.</typeparam>
    /// <param name="work">The work to run.</param>
    /// <returns>A task that is complete when this method returns.</returns>
    internal static Task<T> CompleteAsync<T>(Func<T> work)
    {
        try
        {
            return Task.FromResult(work());
        }
        catch (OperationCanceledException canceled)
        {
            return Task.FromCanceled<T>(canceled.CancellationToken.IsCancellationRequested ? canceled.CancellationToken : new(canceled: true));
        }
#pragma warning disable CA1031 // The failure is not handled here: it is handed to the caller through the task.
        catch (Exception failure)
#pragma warning restore CA1031
        {
            return Task.FromException<T>(failure);
        }
    }
}
