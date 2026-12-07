using System.ComponentModel;

namespace Epic.Reviews.Contracts.Evidence;

/// <summary>
/// Retains an ordered citation and its optional captures.
/// </summary>
/// <param name="Reference">Where the source is: an address, a document name or a standard and section.</param>
/// <param name="Description">Why the source is relevant to the concern; null when not stated.</param>
/// <param name="Captures">Exact passages taken from the source; null when none were captured.</param>
public sealed record CitationPayload(string Reference, string? Description = null, CapturePayload[]? Captures = null);
