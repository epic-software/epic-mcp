using Epic.Reviews.Contracts.Comments;
using Epic.Mcp;

namespace Epic.Modules.Reviews.SchemaText;

/// <summary>
/// Holds what a model reads for the members of the records in the <c>Epic.Reviews.Contracts/Comments</c> folder.
/// </summary>
internal static class CommentsSchemaText
{
    /// <summary>
    /// Gets the text per member.
    /// </summary>
    internal static SchemaDescriptions Descriptions { get; } = new()
    {
        { (CommentAnchorDto value) => value.Path, "File path relative to the repository root, as in the cited code excerpt." },
        { (CommentAnchorDto value) => value.StartLine, "First line the comment covers, counted from 1, inside the cited excerpt." },
        { (CommentAnchorDto value) => value.EndLine, "Last line the comment covers, inclusive; not before startLine." },
        { (CommentAnchorDto value) => value.SourceRevision, "Full Git commit SHA of the cited excerpt, so the comment cannot move to other code." },

        { (CommentReferenceDto value) => value.PullRequest, "The pull request the comment was posted on." },
        { (CommentReferenceDto value) => value.Kind, "General for a comment on the whole pull request, File for a comment on lines of a file." },
        { (CommentReferenceDto value) => value.CommentId, "The provider's own ID of the comment." },
        { (CommentReferenceDto value) => value.ThreadId, "The provider's ID of the discussion thread that holds the comment, or null when the provider has none." }
    };
}
