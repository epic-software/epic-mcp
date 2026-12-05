using System.ComponentModel;

namespace Epic.Reviews.Contracts.Evidence;

/// <summary>
/// Retains the authored outcome and exact execution output.
/// </summary>
public sealed record ExecutionPayload(
    [property: Description("Result of the run, exactly one of: Reproduced, NotReproduced, Inconclusive, Blocked, NotRun.")] string Outcome,
    [property: Description("Who or what ran it, such as a tool or a person; null when unknown.")] string? SuppliedBy = null,
    [property: Description("The exact output of the run, unchanged; null when none was captured.")] string? Output = null);
