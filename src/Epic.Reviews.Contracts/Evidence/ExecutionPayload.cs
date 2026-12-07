namespace Epic.Reviews.Contracts.Evidence;

/// <summary>
/// Retains the authored outcome and exact execution output.
/// </summary>
/// <param name="Outcome">Result of the run, exactly one of: Reproduced, NotReproduced, Inconclusive, Blocked, NotRun.</param>
/// <param name="SuppliedBy">Who or what ran it, such as a tool or a person; null when unknown.</param>
/// <param name="Output">The exact output of the run, unchanged; null when none was captured.</param>
public sealed record ExecutionPayload(string Outcome, string? SuppliedBy = null, string? Output = null);
