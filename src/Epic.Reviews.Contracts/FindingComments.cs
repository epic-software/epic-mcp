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
public sealed record FindingCommentReceipt(Guid OperationKey, string FindingId, string RevisionId, string Body,
    CommentAnchorDto? Placement, FindingCommentStatus Status, CommentReferenceDto? Comment,
    string? Message, DateTimeOffset? PostedAt);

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
    Task<FindingCommentReceipt> PostAsync(PostFindingComment command, CancellationToken cancellationToken);
}
