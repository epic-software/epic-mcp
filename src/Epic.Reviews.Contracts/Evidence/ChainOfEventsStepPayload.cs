namespace Epic.Reviews.Contracts.Evidence;

/// <summary>
/// Retains an ordered step and its optional revision-scoped excerpt identity.
/// </summary>
public sealed record ChainOfEventsStepPayload(string Description, string? CodeExcerptId = null);
