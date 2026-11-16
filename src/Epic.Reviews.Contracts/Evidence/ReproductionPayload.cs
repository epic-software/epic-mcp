using System.ComponentModel;

namespace Epic.Reviews.Contracts.Evidence;

/// <summary>
/// Retains the authored reproduction plan and ordered evidence.
/// </summary>
public sealed record ReproductionPayload(
    [property: Description("Include the environment, preconditions, commands or numbered steps, and expected result.")] string Plan,
    [property: Description("Report only observed executions with actual outcomes and outputs. Use an empty array if none ran and null if run history is unknown.")] ExecutionPayload[]? ExecutionRuns = null,
    [property: Description("Include verification observations with their source revision and provenance when available.")] ObservationPayload[]? Verification = null);
