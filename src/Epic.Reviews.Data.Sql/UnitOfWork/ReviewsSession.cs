namespace Epic.Reviews.Data.Sql;

/// <summary>
/// Gives one unit of work its context and the stores that share it.
/// </summary>
/// <remarks>
/// The stores are created here and not by the service container: they are bound to the context of exactly one
/// operation and must not outlive it. A session belongs to one operation and is not safe for concurrent use.
/// </remarks>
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
        Flags = new FlagStore(db);
        PullRequests = new PullRequestStore(db);
        Publications = new PublicationStore(db);
        Summaries = new ReviewSummaryStore(db);
    }

    /// <summary>
    /// The context of the operation, for single queries and single rows that no store covers.
    /// </summary>
    internal ReviewsDbContext Db { get; }

    /// <summary>
    /// Admits evidence revisions.
    /// </summary>
    internal RevisionStore Revisions { get; }

    /// <summary>
    /// Loads, adds and revises Findings.
    /// </summary>
    internal FindingStore Findings { get; }

    /// <summary>
    /// Loads Flags and moves the pointer to their evidence.
    /// </summary>
    internal FlagStore Flags { get; }

    /// <summary>
    /// Retains pull request observations and the choice to review them.
    /// </summary>
    internal PullRequestStore PullRequests { get; }

    /// <summary>
    /// Loads and stages the publication attempts of Finding comments.
    /// </summary>
    internal PublicationStore Publications { get; }

    /// <summary>
    /// Defines the inventory queries.
    /// </summary>
    internal ReviewSummaryStore Summaries { get; }
}
