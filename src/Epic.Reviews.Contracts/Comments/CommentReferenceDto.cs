using System.Text.Json.Serialization;
using Epic.Reviews.Contracts.PullRequests;

namespace Epic.Reviews.Contracts.Comments;

/// <summary>
/// Distinguishes application intent independently of native comment ID formats.
/// </summary>
/// <remarks>Written as its name on the MCP wire. Storage writes its own numeric form through a converter of its own.</remarks>
[JsonConverter(typeof(JsonStringEnumConverter<CommentKind>))]
public enum CommentKind
{
    /// <summary>
    /// Identifies discussion without a source location.
    /// </summary>
    General,
    /// <summary>
    /// Identifies discussion attached to source lines.
    /// </summary>
    File
}

/// <summary>
/// Keeps native IDs opaque and scoped; a reference does not grant permission to mutate a comment.
/// </summary>
/// <param name="PullRequest">The pull request the comment was posted on.</param>
/// <param name="Kind">General for a comment on the whole pull request, File for a comment on lines of a file.</param>
/// <param name="CommentId">The provider's own ID of the comment.</param>
/// <param name="ThreadId">The provider's ID of the discussion thread that holds the comment, or null when the provider has none.</param>
public sealed record CommentReferenceDto(
    PullRequestLocatorDto PullRequest,
    CommentKind Kind,
    string CommentId,
    string? ThreadId);
