namespace Epic.Index.Pairing;

/// <summary>
/// Holds a comparison with the two listings it was computed from.
/// </summary>
/// <param name="Comparison">Each thing in scope with its state.</param>
/// <param name="Local">What this PC lists of the index.</param>
/// <param name="Host">What the host lists of the index.</param>
/// <param name="LocalReader">Keeps source evidence only for this comparison and the plan derived from it.</param>
/// <param name="HostReader">Reuses pinned source digests when the fetch brings a document for the first time.</param>
internal sealed record PairedListings(IndexComparison Comparison, PlaceListing Local, PlaceListing Host, PlaceReader LocalReader,
    PlaceReader HostReader);
