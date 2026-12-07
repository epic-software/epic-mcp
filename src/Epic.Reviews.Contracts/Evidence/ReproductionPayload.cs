namespace Epic.Reviews.Contracts.Evidence;

/// <summary>
/// Retains the authored reproduction plan and ordered evidence.
/// </summary>
/// <param name="Plan">Include the environment, preconditions, commands or numbered steps, and expected result.</param>
/// <param name="ExecutionRuns">Report only observed executions with actual outcomes and outputs. Use an empty array if none ran and null if run history is unknown.</param>
/// <param name="Verification">Include verification observations with their source revision and provenance when available.</param>
public sealed record ReproductionPayload(
    string Plan,
    ExecutionPayload[]? ExecutionRuns = null,
    ObservationPayload[]? Verification = null);
