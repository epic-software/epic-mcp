using System.Collections.Immutable;
using Epic.Reviews.Contracts;
using Epic.Reviews.Data.Sql.RowMappers;
using Epic.Reviews.Data.Sql.Rows;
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
public sealed partial class SqliteReviewQueryService(ReviewsUnitOfWork unitOfWork, IWorkspaceRepositoryAssignments assignments,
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
            (db, labels, _) =>
            {
                var summaries = new ReviewSummaryStore(db, _logger);
                ReviewPage<FindingSummary> findings = summaries.FindingsPage(labels, query.FindingCursor, query.PageSize, cancellationToken);
                ReviewPage<FlagSummary> flags = summaries.FlagsPage(labels, query.FlagCursor, query.PageSize, cancellationToken);
                string[] ids = findings.Items.Select(finding => finding.Id).ToArray();
                List<string> posted = db.PublicationStore.ListPostedFindingIds(ids, cancellationToken);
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
            (db, labels, checkouts) =>
            {
                Guid[] repositories = [.. labels.Keys];
                var summaries = new ReviewSummaryStore(db, _logger);
                FindingSummary? summary = summaries.FindFinding(findingId, labels, cancellationToken);
                if (summary is null)
                {
                    return null;
                }

                // The summary and the row come from one committed state, so a summary without its row is a bug here, not damaged data.
                FindingRow finding = db.FindingStore.FindWithRevisions(findingId, repositories, cancellationToken)
                    ?? throw new InvalidOperationException("The Finding of a summary was not found in the same read.");
                (ConcernContentRevision initialRevision, ConcernContentRevision currentRevision) = FindingRowMapper.ToRevisions(finding);
                EvidenceRevision initial = EvidenceRevisionMapper.Map(initialRevision);
                EvidenceRevision current = ReferenceEquals(initialRevision, currentRevision) ? initial : EvidenceRevisionMapper.Map(currentRevision);
                ImmutableArray<FindingCommentReceipt> comments = ReadHistory(
                    () => db.PublicationStore.ListForFinding(findingId, cancellationToken),
                    PublicationRowMapper.ToReceipt, findingId, "comment");
                ImmutableArray<FindingIssueReceipt> issues = ReadHistory(
                    () => db.IssuePublicationStore.ListForFinding(findingId, cancellationToken),
                    IssuePublicationRowMapper.ToReceipt, findingId, "issue");
                bool hasPostedComment = comments.IsDefault
                    ? !(ReadHistory(
                        () => db.PublicationStore.ListPostedFindingIds([findingId], cancellationToken),
                        static id => id, findingId, "comment status")).IsDefaultOrEmpty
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
            (db, labels, _) =>
            {
                Guid[] repositories = [.. labels.Keys];
                var summaries = new ReviewSummaryStore(db, _logger);
                FlagSummary? summary = summaries.FindFlag(flagId, labels, cancellationToken);
                if (summary is null)
                {
                    return null;
                }

                // The summary and the row come from one committed state, so a summary without its row is a bug here, not damaged data.
                FlagRow flag = db.FlagStore.Find(flagId, repositories, cancellationToken)
                    ?? throw new InvalidOperationException("The Flag of a summary was not found in the same read.");
                ConcernContentRevision revision = RevisionRowMapper.ToRevision(LoadedNavigation.Require(flag.Revision, nameof(FlagRow.Revision)));
                return new FlagDetail(summary, EvidenceRevisionMapper.Map(revision));
            },
            cancellationToken);
    }

    private ImmutableArray<TReceipt> ReadHistory<TRow, TReceipt>(
        Func<List<TRow>> read, Func<TRow, TReceipt> map, string findingId, string history)
    {
        try
        {
            List<TRow> rows = read();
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

    private Task<T> InSnapshotAsync<T>(Guid workspaceId, Func<ReviewsDbContext, Dictionary<Guid, string>, IReadOnlyList<RepositoryCheckout>, T> read, CancellationToken cancellationToken)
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
                    checkout => checkout.RepositoryId,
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
