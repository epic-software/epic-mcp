using Epic.Reviews.Contracts;
using Epic.Reviews.Data.Sql;
using Epic.Reviews.Domain;
using Epic.Testing;
using Microsoft.EntityFrameworkCore;
using Xunit;
using DomainFinding = Epic.Reviews.Domain.Finding;

namespace Epic.Reviews.Tests.Acceptance;

public sealed class EvidenceAcceptanceTests
{
    /// <summary>
    /// Unavailable evidence inventories must remain absent after persistence and a fresh detail read.
    /// </summary>
    [Fact]
    [EpicRequirement("BR-REVIEW-EVIDENCE")]
    public async Task FindFlagAsync_UnknownInventories_RetainsNulls()
    {
        await using var scenario = await ReviewsScenario.CreateAsync();
        await scenario.RaiseAsync("unknown", new(new("Evidence author")));

        ReviewEvidence evidence = (await scenario.FlagAsync("unknown"))!.Revision.Evidence;

        Assert.Null(evidence.CodeExcerpts);
        Assert.Null(evidence.ChainOfEvents);
        Assert.Null(evidence.Citations);
        Assert.Null(evidence.Reproduction);
        Assert.Equal("Evidence author", evidence.Reporter!.DisplayName);
    }

    /// <summary>
    /// An authored plan is not a recorded execution or verification result.
    /// </summary>
    [Fact]
    [EpicRequirement("BR-REVIEW-EVIDENCE")]
    public async Task FindFlagAsync_PlanOnly_DoesNotInventExecutions()
    {
        await using var scenario = await ReviewsScenario.CreateAsync();
        await scenario.RaiseAsync("plan", new(ReproductionReport: new("Run the queue.")));

        ReviewEvidence evidence = (await scenario.FlagAsync("plan"))!.Revision.Evidence;

        Assert.Equal("Run the queue.", evidence.Reproduction!.Plan);
        Assert.Null(evidence.Reproduction.Runs);
        Assert.Null(evidence.Reproduction.Verification);
        Assert.Null(evidence.Reporter);
    }

    /// <summary>
    /// Explicitly empty inventories must remain present with zero entries rather than become unknown.
    /// </summary>
    [Fact]
    [EpicRequirement("BR-REVIEW-EVIDENCE")]
    public async Task FindFlagAsync_EmptyInventories_RetainsEmptyCollections()
    {
        await using var scenario = await ReviewsScenario.CreateAsync();
        await scenario.RaiseAsync("empty", new(CodeExcerpts: [], ChainOfEvents: [], Citations: [],
            ReproductionReport: new("Run the queue.", [], [])));

        ReviewEvidence evidence = (await scenario.FlagAsync("empty"))!.Revision.Evidence;

        Assert.Empty(evidence.CodeExcerpts!.Value);
        Assert.Empty(evidence.ChainOfEvents!.Value);
        Assert.Empty(evidence.Citations!.Value);
        Assert.Equal("Run the queue.", evidence.Reproduction!.Plan);
        Assert.Empty(evidence.Reproduction.Runs!.Value);
        Assert.Empty(evidence.Reproduction.Verification!.Value);
    }

    /// <summary>
    /// Independently supplied source pins, times and actors must survive projection without swaps.
    /// </summary>
    [Fact]
    [EpicRequirement("BR-REVIEW-EVIDENCE")]
    public async Task FindFlagAsync_RecordedEvidence_RetainsEverySuppliedField()
    {
        await using var scenario = await ReviewsScenario.CreateAsync();
        var recordedAt = new DateTimeOffset(2025, 3, 4, 6, 7, 8, TimeSpan.Zero);
        var reproducedAt = new DateTimeOffset(2025, 1, 2, 9, 10, 11, TimeSpan.Zero);
        await scenario.RaiseAsync("recorded", new(new("Evidence author", "EA", "author-subject"),
            [new(new("excerpt-source", "excerpt-commit", "Queue.cs", "L42-L45"), "Queue();", "excerpt-E")],
            "Canonical assessment", [new("The queue accepts the request.", "excerpt-E")],
            new("Run the queue.", [new("Reproduced", "Execution actor", "Exact output")],
                [new("verification-V", "assessed-repo", "assessed-revision", "verified-source", "verified-commit", "Observed result",
                    new("verified-source", "verified-commit", "Verify.cs", "L81-L89"), recordedAt, reproducedAt,
                    "Verification actor", "Known precondition", "Verification scope")]),
            [new("https://example.test/evidence", "Source description", [new("Exact passage", "Citation author")])]));

        ReviewEvidence evidence = (await scenario.FlagAsync("recorded"))!.Revision.Evidence;

        Assert.Equal(new Contracts.Reporter("Evidence author", "EA", "author-subject"), evidence.Reporter);
        Assert.Equal("Canonical assessment", evidence.ClaimAssessment);
        Contracts.CodeExcerpt excerpt = Assert.Single(evidence.CodeExcerpts!.Value);
        Assert.Equal(("excerpt-E", "excerpt-source", "excerpt-commit", "Queue.cs", "L42-L45", "Queue();"),
            (excerpt.Id, excerpt.RepositoryKey, excerpt.Commit, excerpt.Path, excerpt.SourceLines, excerpt.Text));
        Assert.Null(excerpt.StartLine);
        Assert.Empty(excerpt.HighlightedRanges);
        Assert.Equal(new ChainStep("The queue accepts the request.", "excerpt-E"), Assert.Single(evidence.ChainOfEvents!.Value));
        Assert.Equal("Run the queue.", evidence.Reproduction!.Plan);
        Assert.Equal(new ExecutionEvidence(ExecutionStatus.Reproduced, "Execution actor", "Exact output"), Assert.Single(evidence.Reproduction.Runs!.Value));
        Assert.Equal(new VerificationEvidence("verification-V", "assessed-repo", "assessed-revision", "verified-source", "verified-commit",
            "Observed result", new("verified-source", "verified-commit", "Verify.cs", "L81-L89"), recordedAt, reproducedAt,
            "Verification actor", "Known precondition", "Verification scope"), Assert.Single(evidence.Reproduction.Verification!.Value));
        Contracts.Citation citation = Assert.Single(evidence.Citations!.Value);
        Assert.Equal("https://example.test/evidence", citation.Reference);
        Assert.Equal("Source description", citation.Description);
        Assert.Equal(new Capture("Exact passage", "Citation author"), Assert.Single(citation.Captures!.Value));
    }

    /// <summary>
    /// Persisting a later Finding revision must advance current content without rewriting its accepted initial evidence.
    /// </summary>
    [Fact]
    [EpicRequirement("BR-REVIEW-PROVENANCE")]
    public async Task ReviseAsync_AcceptedFinding_PreservesInitialEvidenceAndDecision()
    {
        await using var scenario = await ReviewsScenario.CreateAsync();
        await scenario.RaiseAsync("provenance");
        FlagDecisionReceipt decision = await scenario.DecideAsync("provenance", FlagVerdict.Accepted);
        var revision = new RegisterFinding("unused", "Updated diagnosis", "Additional evidence", ReviewsScenario.Workspace.ToString("D"),
            "REPO", "revision-next", 1, "High", "", ReviewsScenario.Repository, new(new("Revision author"))).Validate().Revision;

        bool changed = await scenario.ExecuteAsync<SqliteFindingStorageService, bool>((storage, token) =>
            storage.ReviseAsync(decision.FindingId!, revision, ReviewsScenario.DecidedAt.AddMinutes(7), token).AsTask());

        Assert.True(changed);
        await scenario.RestartAsync();
        Contracts.FindingDetail detail = Assert.IsType<Contracts.FindingDetail>(await scenario.FindingAsync(decision.FindingId!));
        Assert.Equal("flag-provenance", detail.InitialRevision.Id);
        Assert.Equal("Queue drops a request", detail.InitialRevision.Title);
        Assert.Equal("Evidence author", detail.InitialRevision.Evidence.Reporter!.DisplayName);
        Assert.Equal("revision-next", detail.CurrentRevision.Id);
        Assert.Equal("Updated diagnosis", detail.CurrentRevision.Title);
        Assert.Equal("Revision author", detail.CurrentRevision.Evidence.Reporter!.DisplayName);
        Assert.Equal(ReviewsScenario.DecidedAt.AddMinutes(7), detail.Summary.UpdatedAt);
        Assert.Equal("Flag raiser", detail.Summary.RaisedBy!.Name);
        Assert.Equal(decision, (await scenario.FlagAsync("provenance"))!.Summary.Decision);
    }

    /// <summary>
    /// Note editing is pure aggregate behavior and must retain both accepted evidence instances and original note provenance.
    /// </summary>
    [Fact]
    [EpicRequirement("BR-REVIEW-PROVENANCE")]
    public void EditNote_AcceptedFinding_PreservesEvidenceInstances()
    {
        var flag = new RegisterFlag("note-flag", ReviewsScenario.Workspace, ReviewsScenario.Repository,
            "Concern", "Consequence", "Flag raiser", new()).Raise("REPO", ReviewsScenario.RaisedAt);
        DomainFinding before = flag.Accept(new("note-finding"), new("note-operation"), "Reviewer", ReviewsScenario.DecidedAt).InitialFinding
            .AddNote(new("note-N"), "Original annotation", ReviewsScenario.DecidedAt.AddMinutes(1));

        DomainFinding edited = before.EditNote(new("note-N"), "Corrected annotation", ReviewsScenario.DecidedAt.AddMinutes(2));

        Assert.Same(before.InitialContentRevision, edited.InitialContentRevision);
        Assert.Same(before.CurrentContentRevision, edited.CurrentContentRevision);
        Assert.Equal("note-flag", edited.Origin.FlagId!.Value);
        Note note = Assert.Single(edited.Notes);
        Assert.Equal("note-N", note.Id.Value);
        Assert.Equal("note-finding", note.FindingId.Value);
        Assert.Equal("Corrected annotation", note.Body);
        Assert.Equal(ReviewsScenario.DecidedAt.AddMinutes(1), note.CreatedAt);
        Assert.Equal(ReviewsScenario.DecidedAt.AddMinutes(2), note.UpdatedAt);
        Assert.Equal("Original annotation", Assert.Single(before.Notes).Body);
    }

    /// <summary>
    /// A bounded overview must remain independent of report-body materialization.
    /// </summary>
    [Fact]
    [EpicRequirement("BR-REVIEW-READS")]
    public async Task ReadAsync_CorruptReport_RetainsBoundedSummary()
    {
        await using var scenario = await ArrangeCorruptReportAsync();

        ReviewSnapshot summary = await scenario.SnapshotAsync(size: 1);

        Assert.Equal("corrupt", Assert.Single(summary.Flags.Items).Id);
        Assert.Equal("Queue drops a request", Assert.Single(summary.Findings.Items).Revision.Title);
        Assert.Equal("corrupt", Assert.Single(summary.Findings.Items).SourceFlagId);
    }

    /// <summary>
    /// Invalid retained UTF-8 is deliberate corruption and must fail Flag detail validation with its integrity cause.
    /// </summary>
    [Fact]
    [EpicRequirement("BR-REVIEW-READS")]
    [EpicRequirement("BR-REVIEW-EVIDENCE")]
    public async Task FindFlagAsync_CorruptReport_ReportsUnavailableEvidence()
    {
        await using var scenario = await ArrangeCorruptReportAsync();

        ReviewStorageException error = await Assert.ThrowsAsync<ReviewStorageException>(() => scenario.FlagAsync("corrupt"));

        Assert.Equal(ReviewStorageFailure.Unavailable, error.Failure);
        Assert.IsType<InvalidDataException>(error.InnerException);
    }

    /// <summary>
    /// Invalid retained UTF-8 must fail Finding detail validation rather than appear as valid evidence.
    /// </summary>
    [Fact]
    [EpicRequirement("BR-REVIEW-READS")]
    [EpicRequirement("BR-REVIEW-EVIDENCE")]
    public async Task FindFindingAsync_CorruptReport_ReportsUnavailableEvidence()
    {
        await using var scenario = await ArrangeCorruptReportAsync();
        string id = Assert.Single((await scenario.SnapshotAsync()).Findings.Items).Id;

        ReviewStorageException error = await Assert.ThrowsAsync<ReviewStorageException>(() => scenario.FindingAsync(id));

        Assert.Equal(ReviewStorageFailure.Unavailable, error.Failure);
        Assert.IsType<InvalidDataException>(error.InnerException);
    }

    private static async Task<ReviewsScenario> ArrangeCorruptReportAsync()
    {
        ReviewsScenario scenario = await ReviewsScenario.CreateAsync();
        try
        {
            await scenario.RaiseAsync("corrupt");
            await scenario.DecideAsync("corrupt", FlagVerdict.Accepted);
            await using (var db = scenario.OpenContext())
                await db.Database.ExecuteSqlRawAsync("UPDATE ContentRevisions SET ReportBytes = X'FF'", scenario.Token);
            await scenario.RestartAsync();
            return scenario;
        }
        catch { await scenario.DisposeAsync(); throw; }
    }
}
