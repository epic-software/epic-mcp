namespace Epic.Designer.Requests;

/// <summary>
/// The fields of a request that creates or edits a field of a concept. The version that an edit read is its
/// precondition.
/// </summary>
/// <param name="Name">Name of the field.</param>
/// <param name="DataType">Data type of the field as free text.</param>
/// <param name="Required">True when every instance of the concept must have a value for the field.</param>
/// <param name="Notes">Free notes, or <see langword="null"/> for none.</param>
public sealed record SaveFieldInput(string Name, string DataType, bool Required, string? Notes = null);
