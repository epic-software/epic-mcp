namespace Epic.Designer.Requests;

/// <summary>
/// The fields of a request that applies a shared requirement to a step. The target names the requirement.
/// </summary>
/// <param name="StepId">ID of an active step (a UUID).</param>
/// <param name="Description">
/// Wording of a new requirement. Required when the ID is new; for an existing ID omit it or repeat its exact wording.
/// </param>
public sealed record LinkRequirementInput(string StepId, string? Description = null);
