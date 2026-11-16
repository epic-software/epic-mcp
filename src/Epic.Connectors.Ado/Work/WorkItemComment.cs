namespace Epic.Connectors.Ado.Work;

/// <summary>
/// One comment in the discussion of a work item.
/// </summary>
/// <param name="Id">The id of the comment.</param>
/// <param name="Author">The display name of the author.</param>
/// <param name="CreatedAt">When the comment was written, in UTC.</param>
/// <param name="Text">The body as stored, which may be HTML.</param>
internal sealed record WorkItemComment(int Id, string Author, DateTimeOffset CreatedAt, string Text);
