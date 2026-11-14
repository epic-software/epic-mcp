using Epic.Reviews.Contracts;

namespace Epic.Reviews.Tests;

/// <summary>
/// Enumerates internal verdict policy and pins each supported outcome independently.
/// </summary>
public static class VerdictCases
{
    /// <summary>
    /// Supplies every defined production verdict to cases whose failed outcome does not need a successful status/count mapping.
    /// </summary>
    public static IEnumerable<object[]> Values => Enum.GetValues<FlagVerdict>().Select(verdict => new object[] { verdict });

    /// <summary>
    /// Supplies independent terminal status and Finding-count expectations for each production verdict.
    /// </summary>
    /// <value>Rows contain verdict, expected FlagStatus and expected Finding count.</value>
    /// <remarks>Enumeration fails when a new verdict lacks an explicit expectation, preventing an unreviewed policy extension from disappearing from the theory.</remarks>
    public static IEnumerable<object[]> Terminal => Enum.GetValues<FlagVerdict>().Select(verdict => verdict switch
    {
        FlagVerdict.Accepted => new object[] { verdict, FlagStatus.Accepted, 1 },
        FlagVerdict.Dismissed => new object[] { verdict, FlagStatus.Dismissed, 0 },
        _ => throw new InvalidOperationException("Add independent expectations for the new verdict.")
    });

    /// <summary>
    /// Supplies the opposing request and retained winner expectations for each terminal verdict.
    /// </summary>
    /// <value>Rows contain winner verdict, opposing verdict, retained FlagStatus and retained Finding count.</value>
    /// <remarks>New production verdicts require an independently specified conflict policy before these rows can enumerate successfully.</remarks>
    public static IEnumerable<object[]> Conflicting => Enum.GetValues<FlagVerdict>().Select(verdict => verdict switch
    {
        FlagVerdict.Accepted => new object[] { verdict, FlagVerdict.Dismissed, FlagStatus.Accepted, 1 },
        FlagVerdict.Dismissed => new object[] { verdict, FlagVerdict.Accepted, FlagStatus.Dismissed, 0 },
        _ => throw new InvalidOperationException("Add the opposing verdict contract for the new verdict.")
    });
}
