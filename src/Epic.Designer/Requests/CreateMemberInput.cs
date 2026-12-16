namespace Epic.Designer.Requests;

/// <summary>
/// The fields of a request that creates a concept inside the concept it targets.
/// </summary>
/// <param name="Role">The containing role on the target concept.</param>
/// <param name="Concept">The new concept.</param>
public sealed record CreateMemberInput(string Role, SaveConceptInput Concept);
