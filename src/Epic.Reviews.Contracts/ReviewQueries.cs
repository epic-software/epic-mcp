using System.Collections.Immutable;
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
/// <param name="Items">The items of this page, newest first.</param>
/// <param name="NextCursor">Pass this as the cursor of the same collection to read the next page; null when no older items remain.</param>
/// <typeparam name="T">The summary contract returned by this collection.</typeparam>
/// <remarks>Exhaustion applies to the current snapshot. New records may appear in later requests.</remarks>
public sealed record ReviewPage<T>(ImmutableArray<T> Items, long? NextCursor);

/// <summary>
/// Reads both pages from one committed state; later requests obtain their own snapshot.
/// </summary>
/// <param name="Findings">One page of Findings: concerns a person accepted.</param>
/// <param name="Flags">One page of Flags: concerns raised for a person to accept or dismiss.</param>
public sealed record ReviewSnapshot(ReviewPage<FindingSummary> Findings, ReviewPage<FlagSummary> Flags);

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
/// <param name="RepositoryId">ID of the registered repository the concern belongs to.</param>
/// <param name="RepositoryName">Display name of that repository, or null when it is no longer registered.</param>
/// <param name="PullRequest">The pull request the concern was found in, or null when there is none.</param>
public sealed record ReviewScope(Guid RepositoryId, string? RepositoryName, PullRequestScope? PullRequest);

/// <summary>
/// Keeps an observed pull request together when provider fields are unavailable.
/// </summary>
/// <param name="Number">Number of the pull request at its provider, or null when it has none.</param>
/// <param name="Url">Address of the pull request page, or null when unknown.</param>
/// <param name="Branch">Source branch of the pull request as last observed, or null when unknown.</param>
public sealed record PullRequestScope(
    long? Number,
    string? Url,
    string? Branch)
{
    /// <summary>
    /// Records when the provider supplied these values so a saved branch can be distinguished from live state.
    /// </summary>
    public DateTimeOffset? ObservedAtUtc { get; init; }
}

/// <summary>
/// Provides list content without materializing a full evidence artifact.
/// </summary>
/// <param name="Id">ID of the evidence revision.</param>
/// <param name="RepositoryKey">Short key of the repository that scopes the revision ID.</param>
/// <param name="Title">Short title of the concern.</param>
/// <param name="Description">The concern and its consequence.</param>
/// <param name="Severity">How severe the concern is.</param>
/// <param name="Reporter">Who reported the concern, or null when not supplied.</param>
public sealed record RevisionSummary(
    string Id,
    string RepositoryKey,
    string Title,
    string Description,
    ReviewSeverity Severity,
    Reporter? Reporter)
{
    /// <summary>
    /// Shows the first retained excerpt location while the full evidence is still unloaded.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public RevisionLocation? Location { get; init; }
}

/// <summary>
/// Shows a retained path in the review inventory without returning the excerpt text.
/// </summary>
/// <param name="Path">The path of the retained source excerpt.</param>
/// <param name="SourceLines">The authored line range, when supplied.</param>
public sealed record RevisionLocation(string Path, string? SourceLines);

/// <summary>
/// Preserves source raising provenance independently of evidence authorship.
/// </summary>
/// <param name="Name">Who raised the Flag.</param>
/// <param name="RaisedAt">When the Flag was raised, as an ISO 8601 time.</param>
/// <param name="FlagDisplayId">Display ID of the Flag, such as FLG-0001.</param>
public sealed record FlagAttribution(string Name, DateTimeOffset RaisedAt, string FlagDisplayId);

/// <summary>
/// Supports Finding navigation without retrieving evidence bodies.
/// </summary>
/// <param name="Id">Retained ID of the Finding.</param>
/// <param name="DisplayId">Display ID people use, such as FND-0001.</param>
/// <param name="Scope">The repository and pull request the Finding belongs to.</param>
/// <param name="Revision">Summary of the latest evidence revision.</param>
/// <param name="InitialRevisionId">ID of the evidence revision the Finding was established with.</param>
/// <param name="SourceFlagId">ID of the Flag the Finding was accepted from, or null when it was registered directly.</param>
/// <param name="RaisedBy">Who raised the source Flag and when, or null when there is none.</param>
/// <param name="CreatedAt">When the Finding was established, as an ISO 8601 time.</param>
/// <param name="UpdatedAt">When the Finding last changed, as an ISO 8601 time.</param>
public sealed record FindingSummary(
    string Id,
    string DisplayId,
    ReviewScope Scope,
    RevisionSummary Revision,
    string InitialRevisionId,
    string? SourceFlagId,
    FlagAttribution? RaisedBy,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt)
{
    /// <summary>
    /// Records that the provider acknowledged a post. Subsequent provider edits, deletion or resolution do not change the Finding.
    /// </summary>
    public bool HasPostedComment { get; init; }

}

/// <summary>
/// Pins the reviewed commit and any known branch independently of pull request scope.
/// </summary>
/// <param name="Branch">The branch under review, or null when unknown.</param>
/// <param name="Commit">The full SHA of the reviewed commit.</param>
/// <param name="CommitUrl">The retained browser URL, or null when unavailable.</param>
public sealed record FlagReviewSource(string? Branch, string Commit, Uri? CommitUrl);

/// <summary>
/// Keeps observation, authorship and decision roles distinct in list responses.
/// </summary>
/// <param name="Id">Retained ID of the Flag.</param>
/// <param name="DisplayId">Display ID people use, such as FLG-0001.</param>
/// <param name="Scope">The repository and pull request the Flag belongs to.</param>
/// <param name="Revision">Summary of the evidence the Flag was raised with.</param>
/// <param name="Status">Raised while undecided, then Accepted or Dismissed.</param>
/// <param name="RaisedBy">Who raised the Flag and when.</param>
/// <param name="Decision">The decision on the Flag, or null while it is undecided.</param>
/// <param name="Source">The branch and commit that were reviewed, or null for older Flags that did not record them.</param>
public sealed record FlagSummary(
    string Id,
    string DisplayId,
    ReviewScope Scope,
    RevisionSummary Revision,
    FlagStatus Status,
    FlagAttribution RaisedBy,
    FlagDecisionReceipt? Decision,
    FlagReviewSource? Source);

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

    /// <summary>
    /// Lets the detail view offer issue creation when the Finding's assigned repository has a resolved GitHub link.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool HasLinkedGitHubRepository { get; init; }
}

/// <summary>
/// Retains the raised evidence after either terminal verdict.
/// </summary>
public sealed record FlagDetail(FlagSummary Summary, EvidenceRevision Revision);
