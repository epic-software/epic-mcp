using System.Text;
using Epic.Reviews.Contracts;
using Epic.Reviews.Data.Sql;
using Epic.Reviews.Domain.Base;
using Microsoft.EntityFrameworkCore;
using Xunit;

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

    internal static async Task<RegisteredFlag> RaiseAsync(ReviewsScenario scenario, EvidencePayload? evidence = null)
    {
        scenario.Clock.Now = ReviewsScenario.RaisedAt;
        try
        {
            return await scenario.ExecuteAsync<IFlagRegistrationStorageService, RegisteredFlag>((storage, token) =>
                storage.RegisterAsync(new(FlagId, ReviewsScenario.Workspace, ReviewsScenario.Repository,
                    "Retry drops its payload", "A retried job loses invoice-42.", "Flag raiser",
                    evidence ?? new(new("Original author", "OA", "original-subject")), ReportMarkdown: ReportA), token).AsTask());
        }
        finally { scenario.Clock.Now = ReviewsScenario.DecidedAt; }
    }

    internal static ReviseFlag Revision(EvidencePayload? evidence = null) =>
        new(FlagId, ReviewsScenario.Workspace, RevisionB, "Retry drops its payload after requeue",
            "The replacement job omits invoice-42.", evidence ?? Complete, Domain.SeverityLevel.High, ReportB);

    internal static Task<RegisteredFlag> ReviseAsync(ReviewsScenario scenario, ReviseFlag? request = null) =>
        scenario.ExecuteAsync<IFlagRegistrationStorageService, RegisteredFlag>((storage, token) =>
            storage.ReviseAsync(request ?? Revision(), token).AsTask());

    internal static async Task ArrangeRevisedAsync(ReviewsScenario scenario)
    {
        await RaiseAsync(scenario);
        await ReviseAsync(scenario);
        await scenario.RestartAsync();
        await DecisionAssertions.RaisedAsync(scenario, FlagId, RevisionB);
    }

    internal static async Task AssertRetainedRevisionsAsync(ReviewsScenario scenario)
    {
        await using var db = scenario.OpenContext();
        ConcernContentRevision[] revisions = await db.Set<ConcernContentRevision>().AsNoTracking()
            .OrderBy(item => EF.Property<string>(item, "RevisionId")).ToArrayAsync(scenario.Token);
        Assert.Equal(new[] { RevisionA, RevisionB }, revisions.Select(item => item.Reference.RevisionId.Value));
        Assert.Equal("Retry drops its payload", revisions[0].Content.Title);
        Assert.Equal(ReportA, Encoding.UTF8.GetString(revisions[0].GetReportBytes()));
        Assert.Equal("Retry drops its payload after requeue", revisions[1].Content.Title);
        Assert.Equal(ReportB, Encoding.UTF8.GetString(revisions[1].GetReportBytes()));
    }

    internal static void AssertComplete(ReviewEvidence evidence)
    {
        Assert.Equal("Evidence author", evidence.Reporter!.DisplayName);
        Assert.Equal("EA", evidence.Reporter.Initials);
        Assert.Equal("author-subject", evidence.Reporter.ExternalSubject);
        Assert.Equal(new[]
        {
            "RetryEndpoint.Retry loads the original job and requests a retry.",
            "RetryService.Requeue constructs a replacement job without copying its payload.",
            "JobRepository.Save retains the replacement with an empty payload."
        }, evidence.ChainOfEvents!.Value.Select(step => step.Description));
        Assert.Equal(new[] { "E1", "E2", "E3" }, evidence.ChainOfEvents.Value.Select(step => step.CodeExcerptId));
        Assert.Collection(evidence.CodeExcerpts!.Value,
            item => Assert.Equal(("E1", "job-source", "job-commit-7", "RetryEndpoint.cs", "L11-L13", "return retryService.Requeue(originalJob);"),
                (item.Id, item.RepositoryKey, item.Commit, item.Path, item.SourceLines, item.Text)),
            item => Assert.Equal(("E2", "job-source", "job-commit-7", "RetryService.cs", "L21-L24", "var retry = new Job();"),
                (item.Id, item.RepositoryKey, item.Commit, item.Path, item.SourceLines, item.Text)),
            item => Assert.Equal(("E3", "job-source", "job-commit-7", "JobRepository.cs", "L31-L33", "database.Save(retry);"),
                (item.Id, item.RepositoryKey, item.Commit, item.Path, item.SourceLines, item.Text)));
        Assert.Equal(Plan, evidence.Reproduction!.Plan);
        Assert.Null(evidence.Reproduction.Runs);
        Assert.Null(evidence.Reproduction.Verification);
    }
}
