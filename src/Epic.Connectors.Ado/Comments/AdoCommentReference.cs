using System.Globalization;
using Epic.Reviews.Contracts.Comments;

namespace Epic.Connectors.Ado.Comments;

/// <summary>
/// Identifies one Azure DevOps comment by the id of its thread and its own id within that thread.
/// </summary>
/// <param name="ThreadId">The id of the thread. Always positive.</param>
/// <param name="CommentId">The id of the comment within its thread. Always positive.</param>
/// <param name="Kind">Whether the thread is anchored to a file or is a general comment.</param>
internal readonly record struct AdoCommentReference(int ThreadId, short CommentId, CommentKind Kind)
{
    /// <summary>
    /// Reads a comment reference as Reviews holds it.
    /// </summary>
    /// <param name="target">The reference, with its ids as text.</param>
    /// <returns>The typed reference.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="target"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    /// The kind is unknown, or an id is no positive number within the range Azure DevOps uses.
    /// </exception>
    internal static AdoCommentReference Parse(CommentReferenceDto target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (!Enum.IsDefined(target.Kind)
            || !int.TryParse(target.ThreadId, NumberStyles.None, CultureInfo.InvariantCulture, out int threadId)
            || threadId <= 0
            || !short.TryParse(target.CommentId, NumberStyles.None, CultureInfo.InvariantCulture, out short commentId)
            || commentId <= 0)
        {
            throw new ArgumentException("Choose a valid Azure DevOps comment reference.", nameof(target));
        }

        return new AdoCommentReference(threadId, commentId, target.Kind);
    }
}
