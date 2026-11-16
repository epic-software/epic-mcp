using Epic.Reviews.Contracts;
using Epic.Reviews.Domain.Base;
using Epic.Reviews.Domain.PullRequests;
using Microsoft.EntityFrameworkCore;
using DomainFinding = Epic.Reviews.Domain.Finding;

namespace Epic.Reviews.Data.Sql;

/// <summary>
/// Gives one unit of work its context and the row stores that share it.
/// </summary>
/// <remarks>A session belongs to one operation and is not safe for concurrent use.</remarks>
internal sealed class ReviewsSession
{
    /// <summary>
    /// Binds the stores to the context of the operation.
    /// </summary>
    /// <param name="db">The operation-owned context.</param>
    internal ReviewsSession(ReviewsDbContext db)
    {
        Db = db;
        Revisions = new RevisionStore(db);
        Findings = new FindingStore(db, Revisions);
        PullRequests = new PullRequestStore(db);
    }

    /// <summary>
    /// The context of the operation, for queries that no store covers.
    /// </summary>
    internal ReviewsDbContext Db { get; }

    /// <summary>
    /// Admits evidence revisions.
    /// </summary>
    internal RevisionStore Revisions { get; }

    /// <summary>
    /// Loads and adds Findings.
    /// </summary>
    internal FindingStore Findings { get; }

    /// <summary>
    /// Retains pull request observations.
    /// </summary>
    internal PullRequestStore PullRequests { get; }
}

/// <summary>
/// Admits immutable evidence revisions into one catalog repository.
/// </summary>
/// <param name="db">The operation-owned context.</param>
internal sealed class RevisionStore(ReviewsDbContext db)
{
    /// <summary>
    /// Stages a revision, or returns the stored row when the same evidence is already retained under that identity.
    /// </summary>
    /// <param name="repositoryId">The catalog repository that owns the revision.</param>
    /// <param name="revision">The evidence to admit.</param>
    /// <param name="cancellationToken">Cancels the lookup.</param>
    /// <returns>The stored or newly staged row.</returns>
    /// <exception cref="ReviewConflictException">The revision identity already belongs to different evidence.</exception>
    /// <exception cref="InvalidDataException">The stored row under that identity is damaged.</exception>
    internal async Task<ContentRevisionRow> AdmitAsync(string repositoryId, ConcernContentRevision revision, CancellationToken cancellationToken)
    {
        string revisionId = revision.Reference.RevisionId.Value;
        ContentRevisionRow? retained = await db.Set<ContentRevisionRow>().FindAsync([repositoryId, revisionId], cancellationToken);
        if (retained is not null)
        {
            return ReviewRowMapper.ToRevision(retained).HasSameContent(revision)
                ? retained
                : throw new ReviewConflictException("Revision identity already belongs to different evidence.");
        }

        ContentRevisionRow row = ReviewRowMapper.ToRow(repositoryId, revision);
        db.Add(row);
        return row;
    }
}

/// <summary>
/// Loads Findings with what their aggregate needs and stages new ones.
/// </summary>
/// <param name="db">The operation-owned context.</param>
/// <param name="revisions">Admits the evidence of a new Finding.</param>
internal sealed class FindingStore(ReviewsDbContext db, RevisionStore revisions)
{
    /// <summary>
    /// Queries Findings together with both revisions and their notes.
    /// </summary>
    /// <returns>A composable query whose rows can be mapped to aggregates.</returns>
    internal IQueryable<FindingRow> WithEvidence() => db.Set<FindingRow>()
        .Include(finding => finding.InitialRevision)
        .Include(finding => finding.CurrentRevision)
        .Include(finding => finding.Notes);

    /// <summary>
    /// Stages a Finding with its evidence, its notes and the request for a display number.
    /// </summary>
    /// <param name="finding">The aggregate to retain.</param>
    /// <param name="repositoryId">The catalog repository that owns it.</param>
    /// <param name="pullRequestId">The retained pull request row to link, or null.</param>
    /// <param name="cancellationToken">Cancels the revision lookups.</param>
    /// <returns>Completion after everything is staged. Nothing is saved.</returns>
    /// <exception cref="ReviewConflictException">A revision identity already belongs to different evidence.</exception>
    internal async Task AddAsync(DomainFinding finding, string repositoryId, string? pullRequestId, CancellationToken cancellationToken)
    {
        ContentRevisionRow initial = await revisions.AdmitAsync(repositoryId, finding.InitialContentRevision, cancellationToken);
        ContentRevisionRow current = finding.CurrentContentRevisionId == finding.InitialContentRevisionId
            ? initial
            : await revisions.AdmitAsync(repositoryId, finding.CurrentContentRevision, cancellationToken);
        FindingRow row = ReviewRowMapper.ToRow(finding, repositoryId, pullRequestId);
        row.InitialRevision = initial;
        row.CurrentRevision = current;
        db.Add(row);
        db.Add(new FindingDisplayNumberRow { FindingId = row.FindingId });
    }
}

/// <summary>
/// Retains the latest observation of a pull request under one local identity per catalog repository.
/// </summary>
/// <param name="db">The operation-owned context.</param>
internal sealed class PullRequestStore(ReviewsDbContext db)
{
    /// <summary>
    /// Stages an observation: a new row for an unknown pull request, or the retained row advanced by the observation.
    /// </summary>
    /// <param name="repositoryId">The catalog repository the observation is retained for.</param>
    /// <param name="observation">The validated provider observation.</param>
    /// <param name="cancellationToken">Cancels the lookup.</param>
    /// <returns>The staged or updated row. Nothing is saved.</returns>
    /// <exception cref="InvalidDataException">The retained row is damaged.</exception>
    internal async Task<PullRequestRow> StageAsync(string repositoryId, PullRequest observation, CancellationToken cancellationToken)
    {
        PullRequestRepository target = observation.TargetRepository;
        string reference = observation.Reference;
        PullRequestRow? retained = await db.Set<PullRequestRow>().SingleOrDefaultAsync(row =>
            row.RepositoryId == repositoryId
            && row.ProviderPrKey == reference
            && row.Provider == target.Provider
            && row.ProviderOrganization == target.Organization
            && row.NativeRepositoryId == target.NativeRepositoryId, cancellationToken);
        if (retained is null)
        {
            // The local identity is a storage key that nothing outside this table depends on.
            PullRequestRow added = ReviewRowMapper.ToRow(observation, repositoryId, Guid.NewGuid().ToString("D"));
            db.Add(added);
            return added;
        }

        var pullRequest = ReviewRowMapper.ToPullRequest(retained);
        pullRequest.ApplyObservation(observation);
        ReviewRowMapper.Apply(pullRequest, retained);
        return retained;
    }
}
