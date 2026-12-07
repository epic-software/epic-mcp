namespace Epic.Providers.Http;

/// <summary>
/// Carries the deadline across retries and body reads so those steps share the caller's budget.
/// </summary>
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
    public CancellationToken Token => _linked.Token;

    /// <summary>
    /// Lets the pipeline preserve the final response when another wait would consume the budget.
    /// </summary>
    public TimeSpan Remaining => _budget - _clock.GetElapsedTime(_started);

    /// <inheritdoc />
    public void Dispose()
    {
        _linked.Dispose();
        _deadline.Dispose();
    }
}
