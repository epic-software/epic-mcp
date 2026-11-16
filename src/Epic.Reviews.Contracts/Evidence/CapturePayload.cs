namespace Epic.Reviews.Contracts.Evidence;

/// <summary>
/// Retains one captured passage and its optional attribution.
/// </summary>
public sealed record CapturePayload(string Passage, string? SuppliedBy = null);
