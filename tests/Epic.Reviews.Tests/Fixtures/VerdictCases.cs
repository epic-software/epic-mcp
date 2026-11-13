using Epic.Reviews.Contracts;

namespace Epic.Reviews.Tests;

/// <summary>
/// Enumerates internal verdict policy and pins each supported outcome independently.
/// </summary>
public static class VerdictCases
{
    public static IEnumerable<object[]> Values => Enum.GetValues<FlagVerdict>().Select(verdict => new object[] { verdict });

    public static IEnumerable<object[]> Terminal => Enum.GetValues<FlagVerdict>().Select(verdict => verdict switch
    {
        FlagVerdict.Accepted => new object[] { verdict, FlagStatus.Accepted, 1 },
        FlagVerdict.Dismissed => new object[] { verdict, FlagStatus.Dismissed, 0 },
        _ => throw new InvalidOperationException("Add independent expectations for the new verdict.")
    });

    public static IEnumerable<object[]> Conflicting => Enum.GetValues<FlagVerdict>().Select(verdict => verdict switch
    {
        FlagVerdict.Accepted => new object[] { verdict, FlagVerdict.Dismissed, FlagStatus.Accepted, 1 },
        FlagVerdict.Dismissed => new object[] { verdict, FlagVerdict.Accepted, FlagStatus.Dismissed, 0 },
        _ => throw new InvalidOperationException("Add the opposing verdict contract for the new verdict.")
    });
}
