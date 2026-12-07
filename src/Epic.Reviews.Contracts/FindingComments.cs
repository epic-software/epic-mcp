using System.Text.Json.Serialization;
using Epic.Reviews.Contracts.Comments;

namespace Epic.Reviews.Contracts;

/// <summary>
/// Binds explicit publication intent to one selected Finding revision and retry identity.
/// </summary>
public sealed record PostFindingComment(Guid WorkspaceId, string FindingId, string RevisionId, Guid OperationKey,
    string Body, CommentAnchorDto? Placement = null);

/// <summary>
/// Separates acknowledged publication from rejection and a write whose outcome cannot be proved.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<FindingCommentStatus>))]
public enum FindingCommentStatus
{
    /// <summary>
    /// Prevents another dispatch after response loss or an interrupted publisher.
    /// </summary>
    Uncertain,
    /// <summary>
    /// Allows an explicit retry after a known rejection without a provider side effect.
    /// </summary>
    Rejected,
    /// <summary>
    /// Requires a validated provider comment reference.
    /// </summary>
    Posted
}

/// <summary>
/// Retains exact published text and coordinates independently of immutable Finding evidence.
/// </summary>
/// <param name="OperationKey">The operation key of the attempt.</param>
/// <param name="FindingId">Retained ID of the Finding.</param>
/// <param name="RevisionId">ID of the evidence revision the comment cites.</param>
/// <param name="Body">The comment text as it was sent.</param>
/// <param name="Placement">The file and lines the comment is attached to, or null for a general comment.</param>
/// <param name="Status">Posted once the provider acknowledged the comment, Rejected when it refused it, Uncertain when the outcome is unknown and must be checked at the provider.</param>
/// <param name="Comment">The posted comment at its provider; null unless the status is Posted.</param>
/// <param name="Message">What to know about a rejected or uncertain attempt; otherwise null.</param>
/// <param name="PostedAt">When the provider acknowledged the comment, as an ISO 8601 time; otherwise null.</param>
public sealed record FindingCommentReceipt(
    Guid OperationKey,
    string FindingId,
    string RevisionId,
    string Body,
    CommentAnchorDto? Placement,
    FindingCommentStatus Status,
    CommentReferenceDto? Comment,
    string? Message,
    DateTimeOffset? PostedAt);

/// <summary>
/// Lets the app publish through Reviews without selecting provider APIs or supplying repository authority.
/// </summary>
public interface IFindingCommentService
{
    /// <summary>
    /// Reuses durable intent after response loss and never redispatches an uncertain operation.
    /// </summary>
    /// <param name="command">The selected workspace, Finding revision, exact text and optional captured placement.</param>
    /// <param name="cancellationToken">Cancels admission and provider access; cancellation cannot undo an external write.</param>
    /// <returns>A durable provider receipt, a known rejection, or an outcome requiring external verification.</returns>
    /// <exception cref="ArgumentNullException">The command is null.</exception>
    /// <exception cref="ReviewValidationException">
    /// A required field is absent, the text is too long, the placement lies outside the captured code, the
    /// repository is not registered in the workspace, or the Finding has no retained pull request.
    /// </exception>
    /// <exception cref="ReviewNotFoundException">The Finding does not exist in the selected workspace.</exception>
    /// <exception cref="ReviewConflictException">
    /// The selected revision is no longer one of the Finding's revisions, or the operation key already belongs
    /// to different content or placement.
    /// </exception>
    /// <exception cref="ReviewStorageException">The publication record cannot be read or written.</exception>
    Task<FindingCommentReceipt> PostAsync(PostFindingComment command, CancellationToken cancellationToken);
}
