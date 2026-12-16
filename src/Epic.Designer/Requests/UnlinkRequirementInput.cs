namespace Epic.Designer.Requests;

/// <summary>
/// The fields of a request that unlinks a shared requirement from a step. The target names the requirement.
/// </summary>
/// <param name="StepId">ID of the step (a UUID).</param>
/// <param name="Reason">Why the link goes, for the person who reads the receipt, or <see langword="null"/> for no reason.</param>
public sealed record UnlinkRequirementInput(string StepId, string? Reason = null);
