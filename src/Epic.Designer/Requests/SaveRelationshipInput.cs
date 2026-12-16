namespace Epic.Designer.Requests;

/// <summary>
/// The fields of a request that saves the relationship at a role of a concept. The version that a replacement read
/// is its precondition.
/// </summary>
/// <param name="TargetId">ID of the concept that the role points to.</param>
/// <param name="Kind">Contains or References.</param>
public sealed record SaveRelationshipInput(string TargetId, string Kind);
