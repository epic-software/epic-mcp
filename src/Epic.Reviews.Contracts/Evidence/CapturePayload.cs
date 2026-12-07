namespace Epic.Reviews.Contracts.Evidence;

/// <summary>
/// Retains one captured passage and its optional attribution.
/// </summary>
/// <param name="Passage">Exact passage quoted from the cited source, unchanged.</param>
/// <param name="SuppliedBy">Who or what supplied the passage, such as a tool or a person; null when unknown.</param>
public sealed record CapturePayload(string Passage, string? SuppliedBy = null);
