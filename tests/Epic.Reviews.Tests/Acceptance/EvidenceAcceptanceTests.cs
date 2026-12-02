using Epic.Reviews.Contracts;
using Epic.Reviews.Contracts.Findings;
using Epic.Reviews.Data.Sql;
using Epic.Reviews.Domain;
using Epic.Reviews.Domain.Base;
using Epic.Reviews.Domain.Flag;
using Epic.Reviews.Findings;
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
    /// <remarks>
    /// <para>Given a persisted Flag whose caller supplied only reporter attribution, read its evidence through a
    /// separate query operation.</para>
    /// <para>Excerpts, chain, citations and reproduction must remain null, while the supplied reporter survives.
    /// This distinguishes unknown inventories from the explicitly empty package in
    /// <see cref="FindFlagAsync_EmptyInventories_RetainsEmptyCollections"/>.</para>
    /// </remarks>
    [Fact]
    [EpicRequirement("BR-REVIEW-EVIDENCE")]
    public async Task FindFlagAsync_UnknownInventories_RetainsNulls()
    {
        await using ReviewsScenario scenario = await ReviewsScenario.CreateAsync();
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
    /// <remarks>
    /// <para>Given a persisted Flag with a nonblank reproduction plan and no supplied reporter, run history or
    /// verification, read its retained evidence.</para>
    /// <para>The authored plan must survive, run and verification inventories must remain null, and no reporter may
    /// be inferred. The test retains a plan as data; it executes no queue operation or reproduction command.</para>
    /// </remarks>
    [Fact]
    [EpicRequirement("BR-REVIEW-EVIDENCE")]
    public async Task FindFlagAsync_PlanOnly_DoesNotInventExecutions()
    {
        await using ReviewsScenario scenario = await ReviewsScenario.CreateAsync();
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
    /// <remarks>
    /// <para>Given a package with explicit empty excerpt, chain, citation, run and verification arrays, persist it
    /// and read the Flag detail.</para>
    /// <para>Every supplied inventory must remain present with zero entries, and the plan must retain its text.
    /// Null inventories would lose the caller's distinction between known empty and unavailable evidence.</para>
    /// </remarks>
    [Fact]
    [EpicRequirement("BR-REVIEW-EVIDENCE")]
    public async Task FindFlagAsync_EmptyInventories_RetainsEmptyCollections()
    {
        await using ReviewsScenario scenario = await ReviewsScenario.CreateAsync();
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
    /// <remarks>
    /// <para>Given independently supplied reporter, excerpt, chain, execution, verification and citation facts, use
    /// distinct source pins, actors and observation times so swapped fields are observable.</para>
    /// <para>The detail projection must retain the exact compared records, collection shapes and source text. The
    /// L-prefixed excerpt placement remains unnumbered, and its highlight inventory stays empty. Reproduced is
    /// supplied fixture evidence, not a result of executing the fictional plan.</para>
    /// </remarks>
    [Fact]
    [EpicRequirement("BR-REVIEW-EVIDENCE")]
    public async Task FindFlagAsync_RecordedEvidence_RetainsEverySuppliedField()
    {
        await using ReviewsScenario scenario = await ReviewsScenario.CreateAsync();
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
    /// <remarks>
    /// <para>Given acceptance created a Finding from the original Flag evidence, persist a new current Finding
    /// revision with a different title, author and explicit update time.</para>
    /// <para>After provider recreation, initial content must still identify the accepted Flag revision and original
    /// author, while current content identifies the new revision and author. Raising attribution and the original
    /// Flag decision receipt remain intact. Exact-revision replay is covered by the retained persistence contract
    /// suite.</para>
    /// </remarks>
    [Fact]
    [EpicRequirement("BR-REVIEW-PROVENANCE")]
    public async Task ReviseAsync_AcceptedFinding_PreservesInitialEvidenceAndDecision()
    {
        await using ReviewsScenario scenario = await ReviewsScenario.CreateAsync();
        await scenario.RaiseAsync("provenance");
        FlagDecisionReceipt decision = await scenario.DecideAsync("provenance", FlagVerdict.Accepted);
        ConcernContentRevision revision = FindingRequestMapper.Admit(new RegisterFindingRequest("unused", "Updated diagnosis", "Additional evidence", ReviewsScenario.Workspace.ToString("D"),
            "REPO", "revision-next", 1, "High", "", ReviewsScenario.Repository, new(new("Revision author")))).Revision;

        bool changed = await scenario.ExecuteAsync<IFindingStorageService, bool>((storage, token) =>
            storage.ReviseAsync(new(decision.FindingId!), revision, ReviewsScenario.DecidedAt.AddMinutes(7), token));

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
    /// <remarks>
    /// <para>Given a newly accepted Finding with one annotation, edit only that Note body at a later fixed time.
    /// The returned immutable aggregate must retain both accepted evidence instances and the Note's identity, owner
    /// and creation time.</para>
    /// <para>The replacement body and edit time must change, while the earlier aggregate still exposes its original
    /// body. This is direct domain behavior: no SQLite round trip, publication, or edit after a later Finding
    /// content revision is exercised.</para>
    /// </remarks>
    [Fact]
    [EpicRequirement("BR-REVIEW-PROVENANCE")]
    public void EditNote_AcceptedFinding_PreservesEvidenceInstances()
    {
        Flag flag = new RegisterFlag("note-flag", ReviewsScenario.Workspace, ReviewsScenario.Repository,
            "Concern", "Consequence", "Flag raiser", ReviewTestData.Source.Commit, new(), Branch: ReviewTestData.Source.Branch).Raise("REPO", ReviewsScenario.RaisedAt);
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
    /// <remarks>
    /// <para>Given acceptance established a Finding, deliberately replace the shared retained report with invalid
    /// bytes. Read one summary item per collection through the public overview query.</para>
    /// <para>The Flag and Finding must still be navigable from summary metadata, including the source Flag link and
    /// Finding title. The companion detail cases check integrity failure; this case does not treat the report
    /// itself as valid.</para>
    /// </remarks>
    [Fact]
    [EpicRequirement("BR-REVIEW-READS")]
    public async Task ReadAsync_CorruptReport_RetainsBoundedSummary()
    {
        await using ReviewsScenario scenario = await ArrangeCorruptReportAsync();

        ReviewSnapshot summary = await scenario.SnapshotAsync(size: 1);

        Assert.Equal("corrupt", Assert.Single(summary.Flags.Items).Id);
        Assert.Equal("Queue drops a request", Assert.Single(summary.Findings.Items).Revision.Title);
        Assert.Equal("corrupt", Assert.Single(summary.Findings.Items).SourceFlagId);
    }

    /// <summary>
    /// Invalid retained UTF-8 is deliberate corruption and must fail Flag detail validation with its integrity cause.
    /// </summary>
    /// <remarks>
    /// <para>Given a retained Flag/Finding pair whose shared report was deliberately corrupted, request the Flag
    /// detail.</para>
    /// <para>The query must throw <c>ReviewStorageException</c> classified Unavailable with an
    /// <c>InvalidDataException</c> integrity cause. This covers the Flag detail materialization path, not every
    /// possible retained-data corruption.</para>
    /// </remarks>
    [Fact]
    [EpicRequirement("BR-REVIEW-READS")]
    [EpicRequirement("BR-REVIEW-EVIDENCE")]
    public async Task FindFlagAsync_CorruptReport_ReportsUnavailableEvidence()
    {
        await using ReviewsScenario scenario = await ArrangeCorruptReportAsync();

        ReviewStorageException error = await Assert.ThrowsAsync<ReviewStorageException>(() => scenario.FlagAsync("corrupt"));

        Assert.Equal(ReviewStorageFailure.Unavailable, error.Failure);
        Assert.IsType<InvalidDataException>(error.InnerException);
    }

    /// <summary>
    /// Invalid retained UTF-8 must fail Finding detail validation rather than appear as valid evidence.
    /// </summary>
    /// <remarks>
    /// <para>Given a retained Flag/Finding pair with corrupted report bytes, obtain the real Finding identity from
    /// the overview and request its detail.</para>
    /// <para>The query must fail as Unavailable with the retained integrity cause. A navigable summary must not
    /// make corrupted initial/current evidence appear valid.</para>
    /// </remarks>
    [Fact]
    [EpicRequirement("BR-REVIEW-READS")]
    [EpicRequirement("BR-REVIEW-EVIDENCE")]
    public async Task FindFindingAsync_CorruptReport_ReportsUnavailableEvidence()
    {
        await using ReviewsScenario scenario = await ArrangeCorruptReportAsync();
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
            await using (ReviewsDbContext db = scenario.OpenContext())
            {
                await db.Database.ExecuteSqlRawAsync("UPDATE ContentRevisions SET ReportBytes = X'FF'", scenario.Token);
            }

            await scenario.RestartAsync();
            return scenario;
        }
        catch { await scenario.DisposeAsync(); throw; }
    }
}
