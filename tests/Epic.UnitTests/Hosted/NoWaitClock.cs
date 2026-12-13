namespace Epic.UnitTests.Hosted;

/// <summary>
/// A clock on which every wait ends at once, so a test runs through every attempt of a retry without waiting. Only its
/// waits matter: the time it tells is the system's.
/// </summary>
internal sealed class NoWaitClock : TimeProvider
{
    /// <inheritdoc/>
    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) =>
        base.CreateTimer(callback, state, TimeSpan.Zero, period);
}
