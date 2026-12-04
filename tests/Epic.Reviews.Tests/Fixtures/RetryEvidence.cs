using System.Text;
using Epic.Reviews.Contracts;
using Epic.Reviews.Contracts.Evidence;
using Epic.Reviews.Data.Sql;
using Epic.Reviews.Domain.Base;
using Epic.Testing;
using Microsoft.EntityFrameworkCore;

namespace Epic.Reviews.Tests;

/// <summary>
/// Supplies the fictional retry concern pinned by the two indexed business scenarios.
/// </summary>
internal static class RetryEvidence
{
    internal const string FlagId = "retry-F";
    internal const string RevisionA = "flag-retry-F";
    internal const string RevisionB = "retry-revision-B";
    internal const string ReportA = "# Revision A\r\nRetry concern before enrichment.\r\n";
    internal const string ReportB = "# Revision B\r\nThe retry loses invoice-42.\r\n";
    internal const string Plan = "Preconditions: A failed job exists with payload \"invoice-42\".\r\n"
        + "1. Request a retry of that job.\r\n2. Load the resulting retry job.\r\n3. Inspect its payload.\r\n"
        + "Expected behavior: The retry retains \"invoice-42\".";
    internal static EvidencePayload Complete => new(new("Evidence author", "EA", "author-subject"),
        [
            new(new("job-source", "job-commit-7", "RetryEndpoint.cs", "L11-L13"), "return retryService.Requeue(originalJob);", "E1"),
            new(new("job-source", "job-commit-7", "RetryService.cs", "L21-L24"), "var retry = new Job();", "E2"),
            new(new("job-source", "job-commit-7", "JobRepository.cs", "L31-L33"), "database.Save(retry);", "E3")
        ],
        "The replacement omits the original payload.",
        [
            new("RetryEndpoint.Retry loads the original job and requests a retry.", "E1"),
            new("RetryService.Requeue constructs a replacement job without copying its payload.", "E2"),
            new("JobRepository.Save retains the replacement with an empty payload.", "E3")
        ],
        new(Plan));

    /// <summary>
    /// Arranges revision A of the fictional retry concern with fixed ownership, raising time and report bytes.
    /// </summary>
    /// <param name="scenario">The isolated scenario whose clock and real registration port are used.</param>
    /// <param name="evidence">Optional initial package; null selects Original author, while Complete supplies the enriched package at creation.</param>
    /// <returns>The real creation receipt for the fixture Flag.</returns>
    /// <remarks>The decision clock is restored even if registration fails. This helper stores supplied evidence; it does not execute a retry job.</remarks>
    internal static async Task<RegisteredFlag> RaiseAsync(ReviewsScenario scenario, EvidencePayload? evidence = null)
    {
        scenario.Clock.Now = ReviewsScenario.RaisedAt;
        try
        {
            return await scenario.ExecuteAsync<IFlagRegistrationService, RegisteredFlag>((storage, token) =>
                storage.RegisterAsync(new(FlagId, ReviewsScenario.Workspace, ReviewsScenario.Repository,
                    "Retry drops its payload", "A retried job loses invoice-42.", "Flag raiser", ReviewTestData.Source.Commit,
                    evidence ?? new(new("Original author", "OA", "original-subject")), ReportMarkdown: ReportA, Branch: ReviewTestData.Source.Branch), token));
        }
        finally { scenario.Clock.Now = ReviewsScenario.DecidedAt; }
    }

    /// <summary>
    /// Keeps B distinguishable from A so a wrong accepted pointer, author, title or report remains observable.
    /// </summary>
    /// <param name="evidence">Optional replacement package; null selects the complete causal chain and plan.</param>
    /// <returns>A caller-owned B request with the fixture's edited title, description, severity and report.</returns>
    internal static ReviseFlag Revision(EvidencePayload? evidence = null) =>
        new(FlagId, ReviewsScenario.Workspace, RevisionB, "Retry drops its payload after requeue",
            "The replacement job omits invoice-42.", evidence ?? Complete, Domain.SeverityLevel.High, ReportB);

    internal static Task<RegisteredFlag> ReviseAsync(ReviewsScenario scenario, ReviseFlag? request = null) =>
        scenario.ExecuteAsync<IFlagRegistrationService, RegisteredFlag>((storage, token) =>
            storage.ReviseAsync(request ?? Revision(), token));

    /// <summary>
    /// Requires Raised B to survive provider recreation before acceptance cases begin their decision act.
    /// </summary>
    /// <param name="scenario">The scenario in which A is raised and then replaced by B.</param>
    /// <remarks>Its setup assertion rejects an incomplete arrangement instead of allowing an acceptance test to run against A or a terminal Flag.</remarks>
    internal static async Task ArrangeRevisedAsync(ReviewsScenario scenario)
    {
        await RaiseAsync(scenario);
        await ReviseAsync(scenario);
        await scenario.RestartAsync();
        await DecisionAssertions.RaisedAsync(scenario, FlagId, RevisionB);
    }

    /// <summary>
    /// Checks the retained A/B inventory, supplied titles and exact report bytes without relying on the current pointer alone.
    /// </summary>
    /// <param name="scenario">The file whose immutable artifacts are read through a new owner context.</param>
    /// <remarks>Projected reporter, chain and reproduction assertions belong to AssertComplete; this helper checks the artifact inventory and reports.</remarks>
    internal static async Task AssertRetainedRevisionsAsync(ReviewsScenario scenario)
    {
        await using ReviewsDbContext db = scenario.OpenContext();
        ReviewTestData.StoredRevision[] revisions = await ReviewTestData.ReadRevisionsAsync(db, scenario.Token);
        await Assert.That(revisions.Select(item => item.RevisionId)).IsEquivalentTo(new[] { RevisionA, RevisionB }, CollectionOrdering.Matching);
        await Assert.That(revisions[0].Title).IsEqualTo("Retry drops its payload");
        await Assert.That(Encoding.UTF8.GetString(revisions[0].ReportBytes)).IsEqualTo(ReportA);
        await Assert.That(revisions[1].Title).IsEqualTo("Retry drops its payload after requeue");
        await Assert.That(Encoding.UTF8.GetString(revisions[1].ReportBytes)).IsEqualTo(ReportB);
    }

    /// <summary>
    /// Checks the authored retry explanation and plan without inferring an execution result.
    /// </summary>
    /// <param name="evidence">The retained projection expected to contain the fixture reporter, E1/E2/E3 chain, source pins and plan.</param>
    /// <remarks>Order, excerpt identity/source fields and absent run/verification inventories are part of this assertion. It does not execute the fictional source snippets.</remarks>
    internal static async Task AssertComplete(ReviewEvidence evidence)
    {
        await Assert.That(evidence.Reporter!.DisplayName).IsEqualTo("Evidence author");
        await Assert.That(evidence.Reporter.Initials).IsEqualTo("EA");
        await Assert.That(evidence.Reporter.ExternalSubject).IsEqualTo("author-subject");
        await Assert.That(evidence.ChainOfEvents!.Value.Select(step => step.Description)).IsEquivalentTo(new[]
        {
            "RetryEndpoint.Retry loads the original job and requests a retry.",
            "RetryService.Requeue constructs a replacement job without copying its payload.",
            "JobRepository.Save retains the replacement with an empty payload."
        }, CollectionOrdering.Matching);
        await Assert.That(evidence.ChainOfEvents.Value.Select(step => step.CodeExcerptId!)).IsEquivalentTo(new[] { "E1", "E2", "E3" }, CollectionOrdering.Matching);
        await Assert.That(evidence.CodeExcerpts!.Value.Select(item => (item.Id!, item.RepositoryKey, item.Commit, item.Path, item.SourceLines!, item.Text)))
            .IsEquivalentTo([("E1", "job-source", "job-commit-7", "RetryEndpoint.cs", "L11-L13", "return retryService.Requeue(originalJob);"),
                ("E2", "job-source", "job-commit-7", "RetryService.cs", "L21-L24", "var retry = new Job();"),
                ("E3", "job-source", "job-commit-7", "JobRepository.cs", "L31-L33", "database.Save(retry);")], CollectionOrdering.Matching);
        await Assert.That(evidence.Reproduction!.Plan).IsEqualTo(Plan);
        await Assert.That(evidence.Reproduction.Runs).IsNull();
        await Assert.That(evidence.Reproduction.Verification).IsNull();
    }
}
