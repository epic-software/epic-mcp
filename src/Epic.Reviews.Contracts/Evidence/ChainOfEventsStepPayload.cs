using System.ComponentModel;

namespace Epic.Reviews.Contracts.Evidence;

/// <summary>
/// Retains an ordered step and its optional revision-scoped excerpt identity.
/// </summary>
public sealed record ChainOfEventsStepPayload(
    [property: Description("What happens in this step, from the trigger toward the consequence.")] string Description,
    [property: Description("The id of the code excerpt in codeExcerpts that shows this step; null when no excerpt applies.")] string? CodeExcerptId = null);
