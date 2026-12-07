using System.Collections.Immutable;
using Epic.Reviews.Contracts;
using Epic.Reviews.Data.Sql.RowMappers;
using Epic.Reviews.Data.Sql.Rows;
using Epic.Reviews.Data.Sql.StoredFormats;
using Epic.Reviews.Data.Sql.Stores;
using Epic.Reviews.Domain.Base;
using Epic.Workspace.Contracts;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Epic.Reviews.Data.Sql;

/// <summary>
/// Answers the review inventory and detail reads of a workspace from SQLite.
/// </summary>
/// <remarks>
/// This is the read side: it projects rows straight onto the published read models. Each request reads one
/// committed state. Summary pages read metadata and authorship without loading report bytes. Detail reads
/// rebuild the pinned revisions and verify their digests. Continuation cursors are exclusive display numbers;
/// they do not keep a snapshot open between requests. A database failure is reported, never shown as an empty
/// inventory.
/// </remarks>
/// <param name="unitOfWork">Runs each read with its own context and the shared failure policy.</param>
/// <param name="assignments">Resolves the repositories of the workspace the caller selected.</param>
/// <param name="catalog">Reads the hosted links for the Finding's assigned repository.</param>
/// <param name="logger">Reports recoverable read-side damage when the host supplies logging.</param>
public sealed partial class SqliteReviewQueryService(ReviewsUnitOfWork unitOfWork, ReviewsWorkspaceAssignments assignments,
    IWorkspaceCatalogQueryService catalog, ILogger<SqliteReviewQueryService>? logger = null) : IReviewQueryService
{
    private const int MaximumPageSize = 100;
    private readonly ILogger<SqliteReviewQueryService> _logger = logger ?? NullLogger<SqliteReviewQueryService>.Instance;

    /// <inheritdoc/>
    public Task<ReviewSnapshot> ReadAsync(ReviewQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (query.PageSize is < 1 or > MaximumPageSize)
        {
            throw new ReviewValidationException($"Page size must be between 1 and {MaximumPageSize}.");
        }

        if (query.FindingCursor is < 0 || query.FlagCursor is < 0)
        {
            throw new ReviewValidationException("Continuation numbers cannot be negative.");
        }

        return InSnapshotAsync(
            query.WorkspaceId,
            async (db, labels, _) =>
            {
                var summaries = new ReviewSummaryStore(db, _logger);
                ReviewPage<FindingSummary> findings = await summaries.FindingsPageAsync(labels, query.FindingCursor, query.PageSize, cancellationToken).ConfigureAwait(false);
                ReviewPage<FlagSummary> flags = await summaries.FlagsPageAsync(labels, query.FlagCursor, query.PageSize, cancellationToken).ConfigureAwait(false);
                string[] ids = findings.Items.Select(finding => finding.Id).ToArray();
                List<string> posted = await db.PublicationStore.ListPostedFindingIdsAsync(ids, cancellationToken).ConfigureAwait(false);
                return new ReviewSnapshot(findings with { Items = [.. findings.Items.Select(finding => finding with { HasPostedComment = posted.Contains(finding.Id) })] }, flags);
            },
            cancellationToken);
    }

    /// <inheritdoc/>
    public Task<FindingDetail?> FindFindingAsync(Guid workspaceId, string findingId, CancellationToken cancellationToken)
    {
        RequireIdentity(findingId, "A Finding identity is required.");
        return InSnapshotAsync<FindingDetail?>(
            workspaceId,
            async (db, labels, checkouts) =>
            {
                string[] repositories = [.. labels.Keys];
                var summaries = new ReviewSummaryStore(db, _logger);
                FindingSummary? summary = await summaries.FindFindingAsync(findingId, labels, cancellationToken)
                    .ConfigureAwait(false);
                if (summary is null)
                {
                    return null;
                }

                // The summary and the row come from one committed state, so a summary without its row is a bug here, not damaged data.
                FindingRow finding = await db.FindingStore.FindWithRevisionsAsync(findingId, repositories, cancellationToken).ConfigureAwait(false)
                    ?? throw new InvalidOperationException("The Finding of a summary was not found in the same read.");
                (ConcernContentRevision initialRevision, ConcernContentRevision currentRevision) = FindingRowMapper.ToRevisions(finding);
                EvidenceRevision initial = EvidenceRevisionMapper.Map(initialRevision);
                EvidenceRevision current = ReferenceEquals(initialRevision, currentRevision) ? initial : EvidenceRevisionMapper.Map(currentRevision);
                ImmutableArray<FindingCommentReceipt> comments = await ReadHistoryAsync(
                    () => db.PublicationStore.ListForFindingAsync(findingId, cancellationToken),
                    PublicationRowMapper.ToReceipt, findingId, "comment").ConfigureAwait(false);
                ImmutableArray<FindingIssueReceipt> issues = await ReadHistoryAsync(
                    () => db.IssuePublicationStore.ListForFindingAsync(findingId, cancellationToken),
                    IssuePublicationRowMapper.ToReceipt, findingId, "issue").ConfigureAwait(false);
                bool hasPostedComment = comments.IsDefault
                    ? !(await ReadHistoryAsync(
                        () => db.PublicationStore.ListPostedFindingIdsAsync([findingId], cancellationToken),
                        static id => id, findingId, "comment status").ConfigureAwait(false)).IsDefaultOrEmpty
                    : comments.Any(comment => comment.Status == FindingCommentStatus.Posted);
                return new FindingDetail(summary with { HasPostedComment = hasPostedComment }, initial, current)
                {
                    Comments = comments,
                    Issues = issues,
                    HasLinkedGitHubRepository = HasLinkedGitHubRepository(
                        checkouts.Single(checkout => checkout.RepositoryId == summary.Scope.RepositoryId), cancellationToken)
                };
            },
            cancellationToken);
    }

    private bool HasLinkedGitHubRepository(RepositoryCheckout checkout, CancellationToken cancellationToken)
    {
        try
        {
            return RepositoryAdmission.SingleHostedIdentity(catalog.FindAssignedRepository(checkout, cancellationToken))
                is { Provider: "github" };
        }
        catch (Exception error) when (error is WorkspaceStorageException or InvalidDataException)
        {
            HostedRepositoryUnreadable(_logger, checkout.RepositoryId, error.GetType().Name);
            return false;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Repository {RepositoryId} has unreadable hosted metadata ({FailureType}).")]
    private static partial void HostedRepositoryUnreadable(ILogger logger, Guid repositoryId, string failureType);

    /// <inheritdoc/>
    public Task<FlagDetail?> FindFlagAsync(Guid workspaceId, string flagId, CancellationToken cancellationToken)
    {
        RequireIdentity(flagId, "A Flag identity is required.");
        return InSnapshotAsync<FlagDetail?>(
            workspaceId,
            async (db, labels, _) =>
            {
                string[] repositories = [.. labels.Keys];
                var summaries = new ReviewSummaryStore(db, _logger);
                FlagSummary? summary = await summaries.FindFlagAsync(flagId, labels, cancellationToken)
                    .ConfigureAwait(false);
                if (summary is null)
                {
                    return null;
                }

                // The summary and the row come from one committed state, so a summary without its row is a bug here, not damaged data.
                FlagRow flag = await db.FlagStore.FindAsync(flagId, repositories, cancellationToken).ConfigureAwait(false)
                    ?? throw new InvalidOperationException("The Flag of a summary was not found in the same read.");
                ConcernContentRevision revision = RevisionRowMapper.ToRevision(LoadedNavigation.Require(flag.Revision, nameof(FlagRow.Revision)));
                return new FlagDetail(summary, EvidenceRevisionMapper.Map(revision));
            },
            cancellationToken);
    }

    private async Task<ImmutableArray<TReceipt>> ReadHistoryAsync<TRow, TReceipt>(
        Func<Task<List<TRow>>> read, Func<TRow, TReceipt> map, string findingId, string history)
    {
        try
        {
            List<TRow> rows = await read().ConfigureAwait(false);
            return [.. rows.Select(map)];
        }
        catch (Exception error) when (ReviewStorageFailures.Translate(error) is ReviewStorageException { Failure: ReviewStorageFailure.Unavailable })
        {
            PublicationHistoryUnreadable(_logger, findingId, history, error.GetType().Name);
            return default;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Finding {FindingId} has unreadable {History} publication history ({FailureType}).")]
    private static partial void PublicationHistoryUnreadable(ILogger logger, string findingId, string history, string failureType);

    private Task<T> InSnapshotAsync<T>(Guid workspaceId, Func<ReviewsDbContext, Dictionary<string, string>, IReadOnlyList<RepositoryCheckout>, Task<T>> read, CancellationToken cancellationToken)
    {
        if (workspaceId == Guid.Empty)
        {
            throw new ReviewValidationException("A workspace ID is required.");
        }

        return unitOfWork.ReadAsync(
            db =>
            {
                // The catalog is read inside the operation, so a catalog failure is reported like a store failure.
                IReadOnlyList<RepositoryCheckout> checkouts = assignments.ListRepositories(workspaceId, cancellationToken: cancellationToken);
                var labels = checkouts.ToDictionary(
                    checkout => StoredRepositoryId.Write(checkout.RepositoryId),
                    checkout => checkout.ShortName ?? checkout.RepositoryName);
                return read(db, labels, checkouts);
            },
            cancellationToken);
    }

    private static void RequireIdentity(string identity, string message)
    {
        if (string.IsNullOrWhiteSpace(identity))
        {
            throw new ReviewValidationException(message);
        }
    }

}
