namespace Epic.Designer.Requests;

/// <summary>
/// The fields of a concept that a request creates or edits. The version that an edit read is its precondition.
/// </summary>
/// <param name="Name">Name of the concept.</param>
/// <param name="Definition">What the concept means in the business.</param>
/// <param name="ReviewStatus">Draft or Approved.</param>
/// <param name="Kind">AggregateRoot, Entity or ValueObject, or <see langword="null"/> for an unclassified concept.</param>
/// <param name="Notes">Free notes, or <see langword="null"/> for none.</param>
public sealed record SaveConceptInput(string Name, string Definition, string ReviewStatus, string? Kind = null, string? Notes = null);
