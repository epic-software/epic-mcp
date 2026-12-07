using System.ComponentModel;

namespace Epic.Reviews.Contracts.Evidence;

/// <summary>
/// Retains an ordered step and its optional revision-scoped excerpt identity.
/// </summary>
/// <param name="Description">What happens in this step, from the trigger toward the consequence.</param>
/// <param name="CodeExcerptId">The id of the code excerpt in codeExcerpts that shows this step; null when no excerpt applies.</param>
public sealed record ChainOfEventsStepPayload(string Description, string? CodeExcerptId = null);
