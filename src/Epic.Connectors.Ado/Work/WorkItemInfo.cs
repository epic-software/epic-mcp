namespace Epic.Connectors.Ado.Work;

/// <summary>
/// Selects the work items to retrieve and what to retrieve with them.
/// </summary>
/// <param name="WorkItemIds">Work item ids as text.</param>
/// <param name="FetchRelated">True to include linked work items other than children, including parents and test cases.</param>
/// <param name="FetchChildren">True to include child work items.</param>
/// <param name="FetchAttachments">True to include attachment metadata.</param>
/// <param name="FetchComments">True to include the discussion comments.</param>
/// <param name="Depth">Positive number of link hops to follow for children and related items.</param>
public sealed record RetrieveWorkItems(IReadOnlyCollection<string> WorkItemIds, bool FetchRelated = false, bool FetchChildren = false,
    bool FetchAttachments = false, bool FetchComments = false, int Depth = 1);

/// <summary>
/// Describes one work item with the links the request asked for.
/// </summary>
/// <param name="Id">Work item id.</param>
/// <param name="Type">Work item type, such as Bug or User Story.</param>
/// <param name="Title">Title.</param>
/// <param name="State">Workflow state.</param>
/// <param name="AssignedTo">Display name of the assignee, null when unassigned.</param>
/// <param name="Fields">Every field by reference name, values as text: identities by display name, dates in ISO 8601.</param>
/// <param name="Children">Child work items, empty when not requested or absent.</param>
/// <param name="Related">Linked work items other than children, including parents, empty when not requested or absent.</param>
/// <param name="Attachments">Attached files, empty when not requested or absent.</param>
/// <param name="Comments">Discussion comments, oldest first, empty when not requested or absent.</param>
public sealed record WorkItemInfo(int Id, string Type, string Title, string State, string? AssignedTo,
    IReadOnlyDictionary<string, string> Fields, IReadOnlyList<WorkItemInfo> Children, IReadOnlyList<WorkItemInfo> Related,
    IReadOnlyList<WorkItemAttachment> Attachments, IReadOnlyList<WorkItemComment> Comments);

/// <summary>
/// Describes one file attached to a work item.
/// </summary>
/// <param name="Id">Attachment id, the argument for a content download.</param>
/// <param name="Name">File name.</param>
/// <param name="Url">Content URL.</param>
public sealed record WorkItemAttachment(Guid Id, string Name, Uri Url);

/// <summary>
/// Describes one discussion comment on a work item.
/// </summary>
/// <param name="Id">Comment id.</param>
/// <param name="Author">Display name of the author.</param>
/// <param name="CreatedAt">Creation time.</param>
/// <param name="Text">Comment body as stored, which may be HTML.</param>
public sealed record WorkItemComment(int Id, string Author, DateTimeOffset CreatedAt, string Text);
