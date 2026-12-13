namespace Epic.Modules.Index.Pairing;

/// <summary>
/// Holds what goes with an index or a document to the other place beside its name and its content.
/// </summary>
/// <remarks>
/// It is read once, with the listing that the comparison is computed from. A run sends these values and does not read
/// them again, so what reaches the host is what the digest of the plan covers.
/// </remarks>
/// <param name="Title">The title, or <see langword="null"/> for a document whose title is its filename without the ending.</param>
/// <param name="Description">The description; empty when there is none.</param>
/// <param name="Size">For a document, the size of its original in bytes as the place lists it; otherwise <see langword="null"/>.</param>
internal sealed record ThingDetails(string? Title, string Description, long? Size = null);
