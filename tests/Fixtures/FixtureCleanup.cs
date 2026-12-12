using System.Runtime.ExceptionServices;

namespace Epic.Testing;

/// <summary>
/// Releases all owned resources so a second cleanup failure cannot hide the first.
/// </summary>
internal static class FixtureCleanup
{
    internal static ValueTask RunAsync(params Func<ValueTask>[] steps) => RunAsync(null, steps);

    internal static async ValueTask RunAsync(Exception? failure, params Func<ValueTask>[] steps)
    {
        List<Exception> failures = failure is null ? [] : [failure];
        foreach (Func<ValueTask> step in steps)
        {
            try
            {
                await step();
            }
            catch (Exception cleanupFailure)
            {
                failures.Add(cleanupFailure);
            }
        }

        if (failures.Count == 1)
        {
            ExceptionDispatchInfo.Throw(failures[0]);
        }

        if (failures.Count > 1)
        {
            throw new AggregateException(failures);
        }
    }
}
