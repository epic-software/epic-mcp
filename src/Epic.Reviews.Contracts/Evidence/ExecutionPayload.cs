namespace Epic.Reviews.Contracts.Evidence;

/// <summary>
/// Retains the authored outcome and exact execution output.
/// </summary>
public sealed record ExecutionPayload(string Outcome, string? SuppliedBy = null, string? Output = null);
