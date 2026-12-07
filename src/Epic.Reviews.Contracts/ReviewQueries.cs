using System.Collections.Immutable;
using System.ComponentModel;
using System.Text.Json.Serialization;

namespace Epic.Reviews.Contracts;

/// <summary>
/// Uses descending display numbers as independent collection continuations.
/// </summary>
/// <param name="WorkspaceId">The workspace whose registered repositories define query scope.</param>
/// <param name="PageSize">The requested item count per collection, from 1 through 100 inclusive.</param>
/// <param name="FindingCursor">An exclusive Finding display-number bound, or null to start with the latest page.</param>
/// <param name="FlagCursor">An independent exclusive Flag display-number bound, or null to start with the latest page.</param>
/// <remarks>The record carries query input. Implementations of <see cref="IReviewQueryService"/> own validation.</remarks>
public sealed record ReviewQuery(Guid WorkspaceId, int PageSize = 50, long? FindingCursor = null, long? FlagCursor = null);

/// <summary>
/// Bounds each collection; a null cursor means that its inventory is exhausted.
/// </summary>
/// <typeparam name="T">The summary contract returned by this collection.</typeparam>
/// <remarks>Exhaustion applies to the current snapshot. New records may appear in later requests.</remarks>
public sealed record ReviewPage<T>(
    [property: Description("The items of this page, newest first.")] ImmutableArray<T> Items,
    [property: Description("Pass this as the cursor of the same collection to read the next page; null when no older items remain.")] long? NextCursor);

/// <summary>
/// Reads both pages from one committed state; later requests obtain their own snapshot.
/// </summary>
public sealed record ReviewSnapshot(
    [property: Description("One page of Findings: concerns a person accepted.")] ReviewPage<FindingSummary> Findings,
    [property: Description("One page of Flags: concerns raised for a person to accept or dismiss.")] ReviewPage<FlagSummary> Flags);

/// <summary>
/// Separates bounded navigation from validated evidence detail reads.
/// </summary>
public interface IReviewQueryService
{
    /// <summary>
    /// Limits each page to 1 through 100 items without loading report blobs.
    /// </summary>
    /// <param name="query">Workspace scope, per-collection page size and independent exclusive cursors.</param>
    /// <param name="cancellationToken">Cancels the query and snapshot completion.</param>
    /// <returns>Two bounded pages from one committed state. Each page has its own continuation cursor.</returns>
    /// <remarks>An unreadable hosted document leaves the local source intact with a null <see cref="FlagReviewSource.CommitUrl"/>.</remarks>
    /// <exception cref="ArgumentNullException">The query is null.</exception>
    /// <exception cref="ReviewValidationException">
    /// The workspace scope is absent, or the page size or a cursor is outside its supported range.
    /// </exception>
    /// <exception cref="OperationCanceledException">Cancellation is requested.</exception>
    /// <exception cref="ReviewStorageException">The retained store is unavailable or fails an integrity check.</exception>
    Task<ReviewSnapshot> ReadAsync(ReviewQuery query, CancellationToken cancellationToken);
    /// <summary>
    /// Returns both validated pinned revisions only for the selected workspace.
    /// </summary>
    /// <param name="workspaceId">The workspace used to check repository membership.</param>
    /// <param name="findingId">The retained Finding identity, not its display number.</param>
    /// <param name="cancellationToken">Cancels the detail read.</param>
    /// <returns>The retained detail, or null when absent or outside workspace scope.</returns>
    /// <exception cref="ReviewValidationException">The workspace or the Finding identity is absent.</exception>
    /// <exception cref="ReviewStorageException">The retained store is unavailable or the pinned evidence fails validation.</exception>
    Task<FindingDetail?> FindFindingAsync(Guid workspaceId, string findingId, CancellationToken cancellationToken);
    /// <summary>
    /// Preserves draft authorship independently of raising and decision provenance.
    /// </summary>
    /// <param name="workspaceId">The workspace used to check repository membership.</param>
    /// <param name="flagId">The retained Flag identity, not its display number.</param>
    /// <param name="cancellationToken">Cancels the detail read.</param>
    /// <returns>The retained detail, or null when absent or outside workspace scope.</returns>
    /// <remarks>An unreadable hosted document leaves the local source intact with a null <see cref="FlagReviewSource.CommitUrl"/>.</remarks>
    /// <exception cref="ReviewValidationException">The workspace or the Flag identity is absent.</exception>
    /// <exception cref="ReviewStorageException">The retained store is unavailable or the pinned evidence fails validation.</exception>
    Task<FlagDetail?> FindFlagAsync(Guid workspaceId, string flagId, CancellationToken cancellationToken);
}

/// <summary>
/// Preserves catalog identity independently of authored repository keys.
/// </summary>
public sealed record ReviewScope(
    [property: Description("ID of the registered repository the concern belongs to.")] Guid RepositoryId,
    [property: Description("Display name of that repository, or null when it is no longer registered.")] string? RepositoryName,
    [property: Description("The pull request the concern was found in, or null when there is none.")] PullRequestScope? PullRequest);

/// <summary>
/// Keeps an observed pull request together when provider fields are unavailable.
/// </summary>
public sealed record PullRequestScope(
    [property: Description("Number of the pull request at its provider, or null when it has none.")] long? Number,
    [property: Description("Address of the pull request page, or null when unknown.")] string? Url,
    [property: Description("Source branch of the pull request as last observed, or null when unknown.")] string? Branch)
{
    /// <summary>
    /// Records when the provider supplied these values so a saved branch can be distinguished from live state.
    /// </summary>
    [Description("When the provider reported these values, as an ISO 8601 time; null when unknown.")]
    public DateTimeOffset? ObservedAtUtc { get; init; }
}

/// <summary>
/// Provides list content without materializing a full evidence artifact.
/// </summary>
public sealed record RevisionSummary(
    [property: Description("ID of the evidence revision.")] string Id,
    [property: Description("Short key of the repository that scopes the revision ID.")] string RepositoryKey,
    [property: Description("Short title of the concern.")] string Title,
    [property: Description("The concern and its consequence.")] string Description,
    [property: Description("How severe the concern is.")] ReviewSeverity Severity,
    [property: Description("Who reported the concern, or null when not supplied.")] Reporter? Reporter);

/// <summary>
/// Preserves source raising provenance independently of evidence authorship.
/// </summary>
public sealed record FlagAttribution(
    [property: Description("Who raised the Flag.")] string Name,
    [property: Description("When the Flag was raised, as an ISO 8601 time.")] DateTimeOffset RaisedAt,
    [property: Description("Display ID of the Flag, such as FLG-0001.")] string FlagDisplayId);

/// <summary>
/// Supports Finding navigation without retrieving evidence bodies.
/// </summary>
public sealed record FindingSummary(
    [property: Description("Retained ID of the Finding. Pass it as findingId.")] string Id,
    [property: Description("Display ID people use, such as FND-0001.")] string DisplayId,
    [property: Description("The repository and pull request the Finding belongs to.")] ReviewScope Scope,
    [property: Description("Summary of the latest evidence revision.")] RevisionSummary Revision,
    [property: Description("ID of the evidence revision the Finding was established with.")] string InitialRevisionId,
    [property: Description("ID of the Flag the Finding was accepted from, or null when it was registered directly.")] string? SourceFlagId,
    [property: Description("Who raised the source Flag and when, or null when there is none.")] FlagAttribution? RaisedBy,
    [property: Description("When the Finding was established, as an ISO 8601 time.")] DateTimeOffset CreatedAt,
    [property: Description("When the Finding last changed, as an ISO 8601 time.")] DateTimeOffset UpdatedAt)
{
    /// <summary>
    /// Records that the provider acknowledged a post. Subsequent provider edits, deletion or resolution do not change the Finding.
    /// </summary>
    [Description("True once a comment for the Finding was posted on its pull request.")]
    public bool HasPostedComment { get; init; }

}

/// <summary>
/// Pins the reviewed commit and any known branch independently of pull request scope.
/// </summary>
/// <param name="Branch">The branch under review, or null when unknown.</param>
/// <param name="Commit">The full SHA of the reviewed commit.</param>
/// <param name="CommitUrl">The retained browser URL, or null when unavailable.</param>
public sealed record FlagReviewSource(
    [property: Description("Branch that was reviewed, or null when unknown.")] string? Branch,
    [property: Description("Full Git commit SHA that was reviewed.")] string Commit,
    [property: Description("Address of the commit at its provider, or null when Epic could not verify it.")] Uri? CommitUrl);

/// <summary>
/// Keeps observation, authorship and decision roles distinct in list responses.
/// </summary>
public sealed record FlagSummary(
    [property: Description("Retained ID of the Flag. Pass it as flagId.")] string Id,
    [property: Description("Display ID people use, such as FLG-0001.")] string DisplayId,
    [property: Description("The repository and pull request the Flag belongs to.")] ReviewScope Scope,
    [property: Description("Summary of the evidence the Flag was raised with.")] RevisionSummary Revision,
    [property: Description("Raised while undecided, then Accepted or Dismissed.")] FlagStatus Status,
    [property: Description("Who raised the Flag and when.")] FlagAttribution RaisedBy,
    [property: Description("The decision on the Flag, or null while it is undecided.")] FlagDecisionReceipt? Decision,
    [property: Description("The branch and commit that were reviewed, or null for older Flags that did not record them.")] FlagReviewSource? Source);

/// <summary>
/// Returns the exact evidence needed by the Finding detail view.
/// </summary>
public sealed record FindingDetail(FindingSummary Summary, EvidenceRevision InitialRevision, EvidenceRevision CurrentRevision)
{
    /// <summary>
    /// Reconciles publication after closing the app or losing a write response. A default array means unreadable history.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public ImmutableArray<FindingCommentReceipt> Comments { get; init; }

    /// <summary>
    /// Shows every attempt to open an issue after closing the app. A default array means unreadable history.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public ImmutableArray<FindingIssueReceipt> Issues { get; init; }
}

/// <summary>
/// Retains the raised evidence after either terminal verdict.
/// </summary>
public sealed record FlagDetail(FlagSummary Summary, EvidenceRevision Revision);
