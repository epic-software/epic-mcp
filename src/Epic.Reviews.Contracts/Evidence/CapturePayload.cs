using System.ComponentModel;

namespace Epic.Reviews.Contracts.Evidence;

/// <summary>
/// Retains one captured passage and its optional attribution.
/// </summary>
public sealed record CapturePayload(
    [property: Description("Exact passage quoted from the cited source, unchanged.")] string Passage,
    [property: Description("Who or what supplied the passage, such as a tool or a person; null when unknown.")] string? SuppliedBy = null);
