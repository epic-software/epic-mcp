using System.Collections.Immutable;
using Epic.Reviews.Contracts;
using Epic.Reviews.Contracts.Findings;
using Epic.Reviews.Data.Sql;
using Epic.Reviews.Domain;
using Epic.Reviews.Domain.Base;
using Epic.Reviews.Domain.Flag;
using Epic.Reviews.Findings;
using Epic.Testing;
using Microsoft.EntityFrameworkCore;
using DomainFinding = Epic.Reviews.Domain.Finding;

namespace Epic.Reviews.Tests.Acceptance;

/// <summary>
/// Pins retained Finding evidence and revision behavior against the Reviews SQLite fixture.
/// </summary>
public sealed class EvidenceAcceptanceTests
{
    private static Task<ReviewsScenario> Sut => ReviewsScenario.CreateAsync();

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
    [Test]
    [EpicRequirement("BR-REVIEW-EVIDENCE")]
    public async Task FindFlagAsync_UnknownInventories_RetainsNulls()
    {
        // Arrange
        await using ReviewsScenario scenario = await Sut;
        await scenario.RaiseAsync("unknown", new(new("Evidence author")));

        // Act
        ReviewEvidence evidence = (await scenario.FlagAsync("unknown"))!.Revision.Evidence;

        // Assert
        await Assert.That(evidence.CodeExcerpts).IsNull();
        await Assert.That(evidence.ChainOfEvents).IsNull();
        await Assert.That(evidence.Citations).IsNull();
        await Assert.That(evidence.Reproduction).IsNull();
        await Assert.That(evidence.Reporter!.DisplayName).IsEqualTo("Evidence author");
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
    [Test]
    [EpicRequirement("BR-REVIEW-EVIDENCE")]
    public async Task FindFlagAsync_PlanOnly_DoesNotInventExecutions()
    {
        // Arrange
        await using ReviewsScenario scenario = await Sut;
        await scenario.RaiseAsync("plan", new(ReproductionReport: new("Run the queue.")));

        // Act
        ReviewEvidence evidence = (await scenario.FlagAsync("plan"))!.Revision.Evidence;

        // Assert
        await Assert.That(evidence.Reproduction!.Plan).IsEqualTo("Run the queue.");
        await Assert.That(evidence.Reproduction.Runs).IsNull();
        await Assert.That(evidence.Reproduction.Verification).IsNull();
        await Assert.That(evidence.Reporter).IsNull();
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
    [Test]
    [EpicRequirement("BR-REVIEW-EVIDENCE")]
    public async Task FindFlagAsync_EmptyInventories_RetainsEmptyCollections()
    {
        // Arrange
        await using ReviewsScenario scenario = await Sut;
        await scenario.RaiseAsync("empty", new(CodeExcerpts: [], ChainOfEvents: [], Citations: [],
            ReproductionReport: new("Run the queue.", [], [])));

        // Act
        ReviewEvidence evidence = (await scenario.FlagAsync("empty"))!.Revision.Evidence;

        // Assert
        await Assert.That(evidence.CodeExcerpts!.Value).IsEmpty();
        await Assert.That(evidence.ChainOfEvents!.Value).IsEmpty();
        await Assert.That(evidence.Citations!.Value).IsEmpty();
        await Assert.That(evidence.Reproduction!.Plan).IsEqualTo("Run the queue.");
        await Assert.That(evidence.Reproduction.Runs!.Value).IsEmpty();
        await Assert.That(evidence.Reproduction.Verification!.Value).IsEmpty();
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
    [Test]
    [EpicRequirement("BR-REVIEW-EVIDENCE")]
    public async Task FindFlagAsync_RecordedEvidence_RetainsEverySuppliedField()
    {
        // Arrange
        await using ReviewsScenario scenario = await Sut;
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

        // Act
        ReviewEvidence evidence = (await scenario.FlagAsync("recorded"))!.Revision.Evidence;

        // Assert
        await Assert.That(evidence.Reporter).IsEqualTo(new Contracts.Reporter("Evidence author", "EA", "author-subject"));
        await Assert.That(evidence.ClaimAssessment).IsEqualTo("Canonical assessment");
        Contracts.CodeExcerpt excerpt = await Assert.That(evidence.CodeExcerpts!.Value).HasSingleItem();
        await Assert.That((excerpt.Id, excerpt.RepositoryKey, excerpt.Commit, excerpt.Path, excerpt.SourceLines, excerpt.Text)).IsEqualTo(("excerpt-E", "excerpt-source", "excerpt-commit", "Queue.cs", "L42-L45", "Queue();"));
        await Assert.That(excerpt.StartLine).IsNull();
        await Assert.That(excerpt.HighlightedRanges).IsEmpty();
        await Assert.That(evidence.ChainOfEvents!.Value.Single()).IsEqualTo(new ChainStep("The queue accepts the request.", "excerpt-E"));
        await Assert.That(evidence.Reproduction!.Plan).IsEqualTo("Run the queue.");
        await Assert.That(evidence.Reproduction.Runs!.Value.Single()).IsEqualTo(new ExecutionEvidence(ExecutionStatus.Reproduced, "Execution actor", "Exact output"));
        await Assert.That(evidence.Reproduction.Verification!.Value.Single()).IsEqualTo(new VerificationEvidence("verification-V", "assessed-repo", "assessed-revision", "verified-source", "verified-commit",
            "Observed result", new("verified-source", "verified-commit", "Verify.cs", "L81-L89"), recordedAt, reproducedAt,
            "Verification actor", "Known precondition", "Verification scope"));
        Contracts.Citation citation = await Assert.That(evidence.Citations!.Value).HasSingleItem();
        await Assert.That(citation.Reference).IsEqualTo("https://example.test/evidence");
        await Assert.That(citation.Description).IsEqualTo("Source description");
        await Assert.That(citation.Captures!.Value.Single()).IsEqualTo(new Capture("Exact passage", "Citation author"));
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
    [Test]
    [EpicRequirement("BR-REVIEW-PROVENANCE")]
    public async Task ReviseAsync_AcceptedFinding_PreservesInitialEvidenceAndDecision()
    {
        // Arrange
        await using ReviewsScenario scenario = await Sut;
        await scenario.RaiseAsync("provenance");
        FlagDecisionReceipt decision = await scenario.DecideAsync("provenance", FlagVerdict.Accepted);
        ConcernContentRevision revision = FindingRequestMapper.Admit(new RegisterFindingRequest("unused", "Updated diagnosis", "Additional evidence", ReviewsScenario.Workspace.ToString("D"),
            "REPO", "revision-next", 1, "High", "", ReviewsScenario.Repository, new(new("Revision author")))).Revision;

        // Act
        bool changed = await scenario.ExecuteAsync<IFindingRevisionStorageService, bool>((storage, token) =>
            storage.ReviseAsync(new(decision.FindingId!), revision, ReviewsScenario.DecidedAt.AddMinutes(7), token));

        // Assert
        await Assert.That(changed).IsTrue();
        await scenario.RestartAsync();
        Contracts.FindingDetail detail = (await Assert.That(await scenario.FindingAsync(decision.FindingId!)).IsTypeOf<Contracts.FindingDetail>())!;
        await Assert.That(detail.InitialRevision.Id).IsEqualTo("flag-provenance");
        await Assert.That(detail.InitialRevision.Title).IsEqualTo("Queue drops a request");
        await Assert.That(detail.InitialRevision.Evidence.Reporter!.DisplayName).IsEqualTo("Evidence author");
        await Assert.That(detail.CurrentRevision.Id).IsEqualTo("revision-next");
        await Assert.That(detail.CurrentRevision.Title).IsEqualTo("Updated diagnosis");
        await Assert.That(detail.CurrentRevision.Evidence.Reporter!.DisplayName).IsEqualTo("Revision author");
        await Assert.That(detail.Summary.UpdatedAt).IsEqualTo(ReviewsScenario.DecidedAt.AddMinutes(7));
        await Assert.That(detail.Summary.RaisedBy!.Name).IsEqualTo("Flag raiser");
        await Assert.That((await scenario.FlagAsync("provenance"))!.Summary.Decision).IsEqualTo(decision);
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
    [Test]
    [EpicRequirement("BR-REVIEW-PROVENANCE")]
    public async Task EditNote_AcceptedFinding_PreservesEvidenceInstances()
    {
        // Arrange
        Flag flag = new RegisterFlag("note-flag", ReviewsScenario.Workspace, ReviewsScenario.Repository,
            "Concern", "Consequence", "Flag raiser", ReviewTestData.Source.Commit, new(), Branch: ReviewTestData.Source.Branch).Raise("REPO", ReviewsScenario.RaisedAt);
        DomainFinding before = flag.Accept(new("note-finding"), new("note-operation"), "Reviewer", ReviewsScenario.DecidedAt).InitialFinding
            .AddNote(new("note-N"), "Original annotation", ReviewsScenario.DecidedAt.AddMinutes(1));

        // Act
        DomainFinding edited = before.EditNote(new("note-N"), "Corrected annotation", ReviewsScenario.DecidedAt.AddMinutes(2));

        // Assert
        await Assert.That(edited.InitialContentRevision).IsSameReferenceAs(before.InitialContentRevision);
        await Assert.That(edited.CurrentContentRevision).IsSameReferenceAs(before.CurrentContentRevision);
        await Assert.That(edited.Origin.FlagId!.Value).IsEqualTo("note-flag");
        Note note = await Assert.That(edited.Notes).HasSingleItem();
        await Assert.That(note.Id.Value).IsEqualTo("note-N");
        await Assert.That(note.FindingId.Value).IsEqualTo("note-finding");
        await Assert.That(note.Body).IsEqualTo("Corrected annotation");
        await Assert.That(note.CreatedAt).IsEqualTo(ReviewsScenario.DecidedAt.AddMinutes(1));
        await Assert.That(note.UpdatedAt).IsEqualTo(ReviewsScenario.DecidedAt.AddMinutes(2));
        await Assert.That((before.Notes.Single()).Body).IsEqualTo("Original annotation");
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
    [Test]
    [EpicRequirement("BR-REVIEW-READS")]
    public async Task ReadAsync_CorruptReport_RetainsBoundedSummary()
    {
        // Arrange
        await using ReviewsScenario scenario = await ArrangeCorruptReportAsync();

        ReviewSnapshot summary = await scenario.SnapshotAsync(size: 1);

        // Act
        var actual = (summary.Flags.Items.Single()).Id;

        // Assert
        await Assert.That(actual).IsEqualTo("corrupt");
        await Assert.That((summary.Findings.Items.Single()).Revision.Title).IsEqualTo("Queue drops a request");
        await Assert.That((summary.Findings.Items.Single()).SourceFlagId).IsEqualTo("corrupt");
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
    [Test]
    [EpicRequirement("BR-REVIEW-READS")]
    [EpicRequirement("BR-REVIEW-EVIDENCE")]
    public async Task FindFlagAsync_CorruptReport_ReportsUnavailableEvidence()
    {
        // Arrange
        await using ReviewsScenario scenario = await ArrangeCorruptReportAsync();

        // Act
        Func<Task<FlagDetail?>> act = () => scenario.FlagAsync("corrupt");

        // Assert
        ReviewStorageException error = (await Assert.That(act).ThrowsExactly<ReviewStorageException>())!;

        await Assert.That(error.Failure).IsEqualTo(ReviewStorageFailure.Unavailable);
        await Assert.That(error.InnerException).IsTypeOf<InvalidDataException>();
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
    [Test]
    [EpicRequirement("BR-REVIEW-READS")]
    [EpicRequirement("BR-REVIEW-EVIDENCE")]
    public async Task FindFindingAsync_CorruptReport_ReportsUnavailableEvidence()
    {
        // Arrange
        await using ReviewsScenario scenario = await ArrangeCorruptReportAsync();

        // Act
        ImmutableArray<FindingSummary> actual = (await scenario.SnapshotAsync()).Findings.Items;

        // Assert
        string id = (await Assert.That(actual).HasSingleItem()).Id;

        ReviewStorageException error = (await Assert.That(() => scenario.FindingAsync(id)).ThrowsExactly<ReviewStorageException>())!;

        await Assert.That(error.Failure).IsEqualTo(ReviewStorageFailure.Unavailable);
        await Assert.That(error.InnerException).IsTypeOf<InvalidDataException>();
    }

    private static async Task<ReviewsScenario> ArrangeCorruptReportAsync()
    {
        ReviewsScenario scenario = await Sut;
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
