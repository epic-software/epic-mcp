namespace Epic.Connectors.Ado.Work;

/// <summary>
/// One work item as the report shows it.
/// </summary>
/// <param name="Id">The id of the work item.</param>
/// <param name="Type">The work item type, such as Bug or User Story.</param>
/// <param name="Title">The title.</param>
/// <param name="State">The workflow state.</param>
/// <param name="AssignedTo">The display name of the assignee, or <see langword="null"/> when unassigned.</param>
/// <param name="Project">The name of the project the work item belongs to.</param>
/// <param name="Fields">
/// Every field by reference name, except the steps XML. Values are text: an identity by its display name, a date
/// in ISO 8601.
/// </param>
/// <param name="Attachments">The attached files.</param>
/// <param name="Comments">The discussion, oldest first.</param>
/// <param name="Steps">
/// The steps in execution order with shared steps expanded in place, for a test case. Empty for any other type.
/// </param>
internal sealed record WorkItemEvidence(
    int Id,
    string Type,
    string Title,
    string State,
    string? AssignedTo,
    string Project,
    IReadOnlyDictionary<string, string> Fields,
    IReadOnlyList<WorkItemAttachment> Attachments,
    IReadOnlyList<WorkItemComment> Comments,
    IReadOnlyList<TestStep> Steps);
