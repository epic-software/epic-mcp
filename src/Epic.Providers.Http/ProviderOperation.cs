namespace Epic.Providers.Http;

/// <summary>
/// Carries the deadline across retries and body reads so those steps share the caller's budget.
/// </summary>
/// <remarks>
/// The budget starts when the instance is created. <see cref="Token"/> and <see cref="Remaining"/> are safe to
/// read from any thread until the instance is disposed. Dispose it once, after the last step that uses its
/// token ended.
/// </remarks>
public sealed class ProviderOperation : IDisposable
{
    private readonly TimeProvider _clock;
    private readonly long _started;
    private readonly TimeSpan _budget;
    private readonly CancellationTokenSource _deadline;
    private readonly CancellationTokenSource _linked;

    /// <summary>
    /// Starts a deadline that cannot extend the caller's cancellation.
    /// </summary>
    /// <param name="clock">Measures the budget.</param>
    /// <param name="budget">The time all steps of the operation may take together.</param>
    /// <param name="cancellationToken">Cancels the operation on behalf of the caller, before the budget runs out.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="budget"/> is no valid timer interval.</exception>
    public ProviderOperation(TimeProvider clock, TimeSpan budget, CancellationToken cancellationToken)
    {
        _clock = clock;
        _started = clock.GetTimestamp();
        _budget = budget;
        _deadline = new(budget, clock);
        _linked = CancellationTokenSource.CreateLinkedTokenSource(_deadline.Token, cancellationToken);
    }

    /// <summary>
    /// Bounds work across all attempts, waits and response reads.
    /// </summary>
    /// <value>A token that is cancelled when the budget runs out or when the caller cancels.</value>
    public CancellationToken Token => _linked.Token;

    /// <summary>
    /// Lets the pipeline preserve the final response when another wait would consume the budget.
    /// </summary>
    /// <value>What is left of the budget. Negative once the budget ran out.</value>
    public TimeSpan Remaining => _budget - _clock.GetElapsedTime(_started);

    /// <summary>
    /// Releases the deadline timer and the link to the caller's token.
    /// </summary>
    public void Dispose()
    {
        _linked.Dispose();
        _deadline.Dispose();
    }
}
