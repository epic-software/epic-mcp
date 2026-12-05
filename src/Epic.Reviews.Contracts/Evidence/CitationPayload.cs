using System.ComponentModel;

namespace Epic.Reviews.Contracts.Evidence;

/// <summary>
/// Retains an ordered citation and its optional captures.
/// </summary>
public sealed record CitationPayload(
    [property: Description("Where the source is: an address, a document name or a standard and section.")] string Reference,
    [property: Description("Why the source is relevant to the concern; null when not stated.")] string? Description = null,
    [property: Description("Exact passages taken from the source; null when none were captured.")] CapturePayload[]? Captures = null);
