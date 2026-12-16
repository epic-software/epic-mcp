namespace Epic.Designer.Requests;

/// <summary>
/// The fields of a request that edits the wording of a shared requirement. The target names the requirement and the
/// precondition the wording version that was read.
/// </summary>
/// <param name="Description">The new wording. Every step that uses the requirement shares it.</param>
public sealed record EditRequirementInput(string Description);
