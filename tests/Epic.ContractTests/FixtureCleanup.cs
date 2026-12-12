using System.Runtime.ExceptionServices;

namespace Epic.ContractTests;

/// <summary>
/// Releases all owned resources so a second cleanup failure cannot hide the first.
/// </summary>
internal static class FixtureCleanup
{
    internal static async ValueTask RunAsync(params Func<ValueTask>[] steps)
    {
        List<Exception> failures = [];
        foreach (Func<ValueTask> step in steps)
        {
            try
            {
                await step();
            }
            catch (Exception failure)
            {
                failures.Add(failure);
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
