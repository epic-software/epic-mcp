using Epic.Reviews.Data.Sql.Stores;

namespace Epic.Reviews.Data.Sql;

/// <summary>
/// Gives one unit of work the stores that share its context.
/// </summary>
/// <remarks>
/// The stores are created here and not by the service container: they are bound to the context of exactly one
/// operation and must not outlive it. The context itself is not handed out; every query and every staged row
/// goes through a store. A session belongs to one operation and is not safe for concurrent use.
/// </remarks>
internal sealed class ReviewsSession
{
    /// <summary>
    /// Binds the stores to the context of the operation.
    /// </summary>
    /// <param name="db">The operation-owned context.</param>
    internal ReviewsSession(ReviewsDbContext db)
    {
        var revisions = new RevisionStore(db);
        Findings = new FindingStore(db, revisions);
        Flags = new FlagStore(db, revisions);
        PullRequests = new PullRequestStore(db);
        Publications = new PublicationStore(db);
        IssuePublications = new IssuePublicationStore(db);
        Summaries = new ReviewSummaryStore(db);
    }

    /// <summary>
    /// Loads, adds and revises Findings.
    /// </summary>
    internal FindingStore Findings { get; }

    /// <summary>
    /// Loads, adds, revises and decides Flags.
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
    /// Loads and stages the attempts to open an issue for a Finding.
    /// </summary>
    internal IssuePublicationStore IssuePublications { get; }

    /// <summary>
    /// Defines the inventory queries.
    /// </summary>
    internal ReviewSummaryStore Summaries { get; }
}
