using System.Collections.Immutable;
using Epic.Database.Migrations;
using Epic.Infra.Sqlite;
using Epic.Reviews;
using Epic.Reviews.Contracts;
using Epic.Reviews.Contracts.Evidence;
using Epic.Reviews.Contracts.Findings;
using Epic.Reviews.Data.Sql;
using Epic.Reviews.Domain.Base;
using Epic.Reviews.Findings;
using Epic.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using DomainFinding = Epic.Reviews.Domain.Finding;

namespace Epic.ContractTests;

[Property("Requirement", "review-workflow")]
public sealed class ReviewWorkflowTests : IDisposable
{
    private readonly TemporaryDirectory _directory = new();
    private Task<Fixture> Sut => Fixture.CreateAsync(_directory);

    public void Dispose() => _directory.Dispose();

    [Test]
    public async Task Decision_PreservesThreeActorsAndReturnsOriginalProvenanceOnReplay()
    {
        // Arrange
        Fixture fixture = await Sut;
        await fixture.RaiseAsync("one");

        // Act
        FlagDetail? before = await fixture.Query.FindFlagAsync(fixture.Workspace, "one", CancellationToken.None);

        // Assert
        await Assert.That(before!.Revision.Evidence.Reporter!.DisplayName).IsEqualTo("Evidence author");
        await Assert.That(before.Summary.RaisedBy.Name).IsEqualTo("Flag raiser");

        FlagDecisionReceipt receipt = await fixture.DecideAsync("one", FlagVerdict.Accepted);
        await Assert.That(receipt.DecidedBy).IsEqualTo("Decision reviewer");
        await Assert.That(receipt.DecidedAt).IsEqualTo(fixture.Now);
        await Assert.That(receipt.FindingId).IsNotNull();
        FlagDecisionReceipt replay = await fixture.Decisions.DecideAsync(new(fixture.Workspace, "one", "flag-one", FlagVerdict.Accepted, "Retrying reviewer"), CancellationToken.None);
        await Assert.That(replay).IsEqualTo(receipt);
        await Assert.That(() => fixture.DecideAsync("one", FlagVerdict.Dismissed)).ThrowsExactly<FlagDecisionConflictException>();
        FlagDetail? flag = await fixture.Query.FindFlagAsync(fixture.Workspace, "one", CancellationToken.None);
        await Assert.That(flag!.Summary.Decision).IsEqualTo(receipt);
        await Assert.That(flag.Summary.Status).IsEqualTo(FlagStatus.Accepted);
        await Assert.That(flag.Revision.Evidence.Reporter!.DisplayName).IsEqualTo("Evidence author");
        Reviews.Contracts.FindingDetail? finding = await fixture.Query.FindFindingAsync(fixture.Workspace, receipt.FindingId!, CancellationToken.None);
        await Assert.That(finding!.Summary.RaisedBy!.Name).IsEqualTo("Flag raiser");
        await Assert.That(finding.CurrentRevision.Evidence.Reporter!.DisplayName).IsEqualTo("Evidence author");
        await Assert.That(finding.Summary.Scope.RepositoryId).IsEqualTo(fixture.Repository);
        await Assert.That(finding.CurrentRevision.RepositoryKey).IsEqualTo("Repository");
    }

    [Test]
    public async Task ConcurrentAcceptance_EstablishesExactlyOneFinding()
    {
        // Arrange
        Fixture fixture = await Sut;
        await fixture.RaiseAsync("concurrent");

        // Act
        FlagDecisionReceipt[] receipts = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Task.Run(() => fixture.DecideAsync("concurrent", FlagVerdict.Accepted))));

        // Assert
        await Assert.That(receipts[1]).IsEqualTo(receipts[0]);
        ReviewSnapshot snapshot = await fixture.Query.ReadAsync(new(fixture.Workspace), CancellationToken.None);
        await Assert.That((snapshot.Findings.Items.Single()).Id).IsEqualTo(receipts[0].FindingId);
        await Assert.That((snapshot.Flags.Items.Single()).Decision).IsEqualTo(receipts[0]);
    }

    [Test]
    [Arguments(FlagVerdict.Accepted)]
    [Arguments(FlagVerdict.Dismissed)]
    public async Task CancellationAndCommitFailure_LeaveNoPartialDecisionAndAllowRetry(FlagVerdict verdict)
    {
        // Arrange
        Fixture fixture = await Sut;
        await fixture.RaiseAsync("failure");

        // Act
        Func<Task> act = () => fixture.Decisions.DecideAsync(
            new(fixture.Workspace, "failure", "flag-failure", verdict, "reviewer"), new CancellationToken(true));

        // Assert
        await Assert.That(act).Throws<OperationCanceledException>();
        await using (EpicDbContext db = EpicDbContextFactory.Create(fixture.Path))
        {
            await db.Database.ExecuteSqlRawAsync("""
                CREATE TABLE decision_commit_probe (finding_id TEXT REFERENCES Findings(FindingId) DEFERRABLE INITIALLY DEFERRED);
                CREATE TRIGGER fail_decision_commit AFTER INSERT ON FlagDecisions
                BEGIN INSERT INTO decision_commit_probe VALUES ('absent'); END;
                """);
        }
        ReviewStorageException failure = (await Assert.That(() => fixture.DecideAsync("failure", verdict)).ThrowsExactly<ReviewStorageException>())!;
        await Assert.That(failure.Failure).IsEqualTo(ReviewStorageFailure.OutcomeUnknown);
        await Assert.That(failure.InnerException).IsTypeOf<SqliteException>();
        ReviewSnapshot unchanged = await fixture.Query.ReadAsync(new(fixture.Workspace), CancellationToken.None);
        await Assert.That(unchanged.Findings.Items).IsEmpty();
        await Assert.That((unchanged.Flags.Items.Single()).Status).IsEqualTo(FlagStatus.Raised);
        await using (EpicDbContext db = EpicDbContextFactory.Create(fixture.Path))
        {
            await db.Database.ExecuteSqlRawAsync("DROP TRIGGER fail_decision_commit");
        }

        FlagDecisionReceipt receipt = await fixture.DecideAsync("failure", verdict);
        await Assert.That(receipt.Verdict).IsEqualTo(verdict);
        await Assert.That(receipt.FindingId is not null).IsEqualTo(verdict == FlagVerdict.Accepted);
        await Assert.That(await fixture.DecideAsync("failure", verdict)).IsEqualTo(receipt);
    }

    [Test]
    public async Task ForeignAndUnknownIdentities_CannotReadOrDecideEvidence()
    {
        // Arrange
        Fixture fixture = await Sut;
        await fixture.RaiseAsync("scoped");
        var foreign = Guid.NewGuid();

        // Act
        Func<Task> act = () => fixture.Decisions.DecideAsync(new(foreign, "scoped", "flag-scoped", FlagVerdict.Accepted, "reviewer"), CancellationToken.None);

        // Assert
        await Assert.That(act).ThrowsExactly<FlagNotFoundException>();
        await Assert.That(() => fixture.DecideAsync("absent", FlagVerdict.Accepted)).ThrowsExactly<FlagNotFoundException>();
        await Assert.That(await fixture.Query.FindFlagAsync(foreign, "scoped", CancellationToken.None)).IsNull();
        FlagDecisionReceipt receipt = await fixture.DecideAsync("scoped", FlagVerdict.Accepted);
        await Assert.That(await fixture.Query.FindFindingAsync(foreign, receipt.FindingId!, CancellationToken.None)).IsNull();
    }

    [Test]
    public async Task Detail_PreservesCanonicalAssessmentExecutionsVerificationAndCapturedCitations()
    {
        // Arrange
        Fixture fixture = await Sut;
        await fixture.RaiseAsync("evidence", new(
            new("Evidence author", "EA", "subject"),
            [new(new("source-repository", "commit", "Queue.cs", "L42-L45"), "Queue();", "excerpt")],
            "Canonical assessment without imported metadata.", [new("The queue accepts the request.", "excerpt")],
            new("Run the queue.", [new("Reproduced", "Runner", "Exact output")],
                [new("observation", "REPO", "flag-evidence", "source-repository", "commit", "Verified",
                    new("source-repository", "commit", "Queue.cs", "L42-L45"), fixture.Now, fixture.Now, "Verifier", "Precondition", "Scope")]),
            [new("https://example.test/evidence", "Source description", [new("Exact passage", "Source author")])]));
        FlagDetail detail = (await fixture.Query.FindFlagAsync(fixture.Workspace, "evidence", CancellationToken.None))!;

        // Act
        ReviewEvidence evidence = detail.Revision.Evidence;

        // Assert
        await Assert.That(evidence.ClaimAssessment).IsEqualTo("Canonical assessment without imported metadata.");
        await Assert.That(detail.Revision.Presentation.ClaimRationale).IsNull();
        CodeExcerpt excerpt = await Assert.That(evidence.CodeExcerpts!.Value).HasSingleItem();
        await Assert.That(excerpt.RepositoryKey).IsEqualTo("source-repository");
        await Assert.That(excerpt.SourceLines).IsEqualTo("L42-L45");
        await Assert.That(excerpt.StartLine).IsNull();
        await Assert.That((evidence.Reproduction!.Runs!.Value.Single()).Output).IsEqualTo("Exact output");
        VerificationEvidence verification = await Assert.That(evidence.Reproduction.Verification!.Value).HasSingleItem();
        await Assert.That(verification.SuppliedAuthority).IsEqualTo("Verifier");
        await Assert.That(verification.Location!.RepositoryKey).IsEqualTo("source-repository");
        Capture capture = await Assert.That((evidence.Citations!.Value.Single()).Captures!.Value).HasSingleItem();
        await Assert.That(capture.Passage).IsEqualTo("Exact passage");
        await Assert.That(capture.SuppliedBy).IsEqualTo("Source author");
    }

    [Test]
    public async Task Detail_KeepsUnknownAndEmptyEvidenceInventoriesDistinct()
    {
        // Arrange
        Fixture fixture = await Sut;
        await fixture.RaiseAsync("unknown", new(ReproductionReport: new("Plan", null, null)));
        await fixture.RaiseAsync("empty", new(CodeExcerpts: [], ChainOfEvents: [], ReproductionReport: new("Plan", [], []), Citations: []));
        ReviewEvidence unknown = (await fixture.Query.FindFlagAsync(fixture.Workspace, "unknown", CancellationToken.None))!.Revision.Evidence;

        // Act
        ReviewEvidence empty = (await fixture.Query.FindFlagAsync(fixture.Workspace, "empty", CancellationToken.None))!.Revision.Evidence;

        // Assert
        await Assert.That(unknown.CodeExcerpts).IsNull();
        await Assert.That(unknown.Reproduction!.Runs).IsNull();
        await Assert.That(unknown.Reproduction.Verification).IsNull();
        await Assert.That(empty.CodeExcerpts!.Value).IsEmpty();
        await Assert.That(empty.Reproduction!.Runs!.Value).IsEmpty();
        await Assert.That(empty.Reproduction.Verification!.Value).IsEmpty();
        await Assert.That(empty.Citations!.Value).IsEmpty();
    }

    [Test]
    [Arguments("42-45", 42)]
    [Arguments("42", 42)]
    [Arguments("L42-L45", null)]
    [Arguments("45-42", null)]
    [Arguments("0", null)]
    [Arguments("999999999999999999", null)]
    public async Task SourceNumbering_RecognizesOnlyExplicitPositiveNumericCoordinates(string lines, int? start)
    {
        // Arrange
        Fixture fixture = await Sut;
        await fixture.RaiseAsync("lines", new(CodeExcerpts: [new(new("source", "commit", "File.cs", lines), "text", "excerpt")]));

        // Act
        FlagDetail? detail = await fixture.Query.FindFlagAsync(fixture.Workspace, "lines", CancellationToken.None);

        // Assert
        CodeExcerpt excerpt = await Assert.That(detail!.Revision.Evidence.CodeExcerpts!.Value).HasSingleItem();
        await Assert.That(excerpt.StartLine).IsEqualTo(start);
        await Assert.That(excerpt.SourceLines).IsEqualTo(lines);
    }

    [Test]
    public async Task Overview_PagesBothCollectionsWithoutLoadingReportBlobsAndDetailStillChecksIntegrity()
    {
        // Arrange
        var commands = new RecordedCommands();
        Fixture fixture = await Fixture.CreateAsync(_directory, commands);
        for (var i = 0; i < 5; i++)
        {
            await fixture.RaiseAsync("page-" + i);
        }

        await fixture.DecideAsync("page-0", FlagVerdict.Accepted);
        await fixture.DecideAsync("page-1", FlagVerdict.Accepted);
        commands.Sql.Clear();

        // Act
        ReviewSnapshot first = await fixture.Query.ReadAsync(new(fixture.Workspace, 2), CancellationToken.None);

        // Assert
        await Assert.That(first.Findings.Items.Length).IsEqualTo(2);
        await Assert.That(first.Findings.NextCursor).IsNull();
        await Assert.That(first.Flags.Items.Select(flag => flag.Id)).IsEquivalentTo(new[] { "page-4", "page-3" }, CollectionOrdering.Matching);
        await Assert.That(first.Flags.NextCursor).IsNotNull();
        foreach (var sql in commands.Sql)
        {
            await Assert.That(sql).DoesNotContain("ReportBytes", StringComparison.Ordinal);
        }
        ReviewSnapshot second = await fixture.Query.ReadAsync(new(fixture.Workspace, 2, 0, first.Flags.NextCursor), CancellationToken.None);
        ReviewSnapshot third = await fixture.Query.ReadAsync(new(fixture.Workspace, 2, 0, second.Flags.NextCursor), CancellationToken.None);
        await Assert.That(second.Findings.Items).IsEmpty();
        await Assert.That(second.Flags.Items.Concat(third.Flags.Items).Select(flag => flag.Id)).IsEquivalentTo(new[] { "page-2", "page-1", "page-0" }, CollectionOrdering.Matching);
        await Assert.That(third.Flags.NextCursor).IsNull();
        await using (EpicDbContext db = EpicDbContextFactory.Create(fixture.Path))
        {
            await db.Database.ExecuteSqlRawAsync("UPDATE ContentRevisions SET ReportBytes = X'78' WHERE RevisionId = 'flag-page-4'");
        }

        await Assert.That((await fixture.Query.ReadAsync(new(fixture.Workspace), CancellationToken.None)).Flags.Items).IsNotEmpty();
        ReviewStorageException corrupt = (await Assert.That(() => fixture.Query.FindFlagAsync(fixture.Workspace, "page-4", CancellationToken.None)).ThrowsExactly<ReviewStorageException>())!;
        await Assert.That(corrupt.Failure).IsEqualTo(ReviewStorageFailure.Unavailable);
        await Assert.That(corrupt.InnerException).IsTypeOf<InvalidDataException>();
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Overview_ReadsOnlyTheStoredDocumentsOfTheRequestedPage(bool findingPage)
    {
        // Arrange
        Fixture fixture = await Sut;
        for (var i = 0; i < 5; i++)
        {
            await fixture.RaiseAsync("page-" + i);
        }

        await fixture.DecideAsync("page-0", FlagVerdict.Accepted);
        await fixture.DecideAsync("page-3", FlagVerdict.Accepted);
        await fixture.DecideAsync("page-4", FlagVerdict.Accepted);
        await using (EpicDbContext db = EpicDbContextFactory.Create(fixture.Path))
        {
            // The second-newest Flag and Finding share the look-ahead revision for a one-item page.
            const string Damaged = "{";
            await db.Database.ExecuteSqlAsync($"UPDATE ContentRevisions SET ContentJson = {Damaged} WHERE RevisionId = 'flag-page-3'");
        }

        // Keep the other collection out of scope so each case exercises its paging path independently.
        ReviewSnapshot newest = await fixture.Query.ReadAsync(
            new(fixture.Workspace, 1, FindingCursor: findingPage ? null : 0L, FlagCursor: findingPage ? 0L : null),
            CancellationToken.None);

        // Act
        long? nextCursor;

        // Assert
        if (findingPage)
        {
            await Assert.That((newest.Findings.Items.Single()).SourceFlagId).IsEqualTo("page-4");
            nextCursor = newest.Findings.NextCursor;
        }
        else
        {
            await Assert.That((newest.Flags.Items.Single()).Id).IsEqualTo("page-4");
            nextCursor = newest.Flags.NextCursor;
        }

        await Assert.That(nextCursor).IsNotNull();
        ReviewStorageException damaged = (await Assert.That(() => fixture.Query.ReadAsync(
            new(fixture.Workspace, 1, FindingCursor: findingPage ? nextCursor : 0L, FlagCursor: findingPage ? 0L : nextCursor),
            CancellationToken.None)).ThrowsExactly<ReviewStorageException>())!;
        await Assert.That(damaged.Failure).IsEqualTo(ReviewStorageFailure.Unavailable);
    }

    [Test]
    [Arguments(false, "Title")]
    [Arguments(false, "ShortDescription")]
    [Arguments(false, "Severity")]
    [Arguments(true, "Title")]
    [Arguments(true, "ShortDescription")]
    [Arguments(true, "Severity")]
    public async Task Detail_RejectsSummaryMetadataThatDiffersFromCanonicalEvidence(bool accepted, string column)
    {
        // Arrange
        Fixture fixture = await Sut;
        await fixture.RaiseAsync("metadata");

        // Act
        FlagDecisionReceipt? receipt = accepted ? await fixture.DecideAsync("metadata", FlagVerdict.Accepted) : null;

        // Assert
        await using (EpicDbContext db = EpicDbContextFactory.Create(fixture.Path))
        {
            await Assert.That(new[] { "Title", "ShortDescription", "Severity" }).Contains(column);
            var sql = column switch
            {
                "Title" => "UPDATE ContentRevisions SET Title = 'tampered' WHERE RevisionId = 'flag-metadata'",
                "ShortDescription" => "UPDATE ContentRevisions SET ShortDescription = 'tampered' WHERE RevisionId = 'flag-metadata'",
                _ => "UPDATE ContentRevisions SET Severity = 'tampered' WHERE RevisionId = 'flag-metadata'"
            };
            await db.Database.ExecuteSqlRawAsync(sql);
        }

        ReviewStorageException failure = (await Assert.That(async () =>
        {
            if (receipt is null)
            {
                await fixture.Query.FindFlagAsync(fixture.Workspace, "metadata", CancellationToken.None);
            }
            else
            {
                await fixture.Query.FindFindingAsync(fixture.Workspace, receipt.FindingId!, CancellationToken.None);
            }
        }).ThrowsExactly<ReviewStorageException>())!;
        await Assert.That(failure.Failure).IsEqualTo(ReviewStorageFailure.Unavailable);
        await Assert.That(failure.InnerException).IsTypeOf<InvalidDataException>();
    }

    [Test]
    [Arguments("initial", "{")]
    [Arguments("initial", "[]")]
    [Arguments("current", "[]")]
    [Arguments("current", "{\"Severity\":[]}")]
    [Arguments("current", "{\"Title\":\"\",\"ShortDescription\":\"Consequence\",\"Severity\":{\"Value\":\"High\"}}")]
    [Arguments("flag", "[]")]
    public async Task Detail_TranslatesMalformedStoredJsonToStorageFailure(string target, string json)
    {
        // Arrange
        Fixture fixture = await Sut;
        await fixture.RaiseAsync("json");
        FlagDecisionReceipt receipt = await fixture.DecideAsync("json", FlagVerdict.Accepted);
        SqliteFindingStorageService findings = ReviewAdapters.Findings(new Factory(fixture.Path));
        FindingResponse original = (await ReviewAdapters.FindingService(new Factory(fixture.Path)).GetAsync(receipt.FindingId!, CancellationToken.None))!;
        ConcernContentRevision next = FindingRequestMapper.Admit(new RegisterFindingRequest("next", "Current", "Consequence", "owner",
            original.Detail!.InitialRevision.RepositoryKey, "current", 1, "High", "", fixture.Repository)).Revision;
        await findings.ReviseAsync(new(receipt.FindingId!), next, fixture.Now.AddMinutes(1), CancellationToken.None);
        await using (EpicDbContext db = EpicDbContextFactory.Create(fixture.Path))
        {
            var revision = target == "current" ? "current" : "flag-json";
            await db.Database.ExecuteSqlAsync($"UPDATE ContentRevisions SET ContentJson = {json} WHERE RevisionId = {revision}");
        }

        // Act
        Func<Task> act = async () =>
        {
            if (target == "flag")
            {
                await fixture.Query.FindFlagAsync(fixture.Workspace, "json", CancellationToken.None);
            }
            else
            {
                await fixture.Query.FindFindingAsync(fixture.Workspace, receipt.FindingId!, CancellationToken.None);
            }
        };

        // Assert
        ReviewStorageException failure = (await Assert.That(act).ThrowsExactly<ReviewStorageException>())!;
        await Assert.That(failure.Failure).IsEqualTo(ReviewStorageFailure.Unavailable);
        if (json.Contains("Consequence", StringComparison.Ordinal))
        {
            await Assert.That(failure.InnerException).IsTypeOf<InvalidDataException>();
        }
        else
        {
            await Assert.That(failure.InnerException).IsAssignableTo<System.Text.Json.JsonException>();
        }
    }

    [Test]
    [Arguments(0)]
    [Arguments(101)]
    public async Task Overview_RejectsUnboundedPageSizes(int size)
    {
        // Arrange
        Fixture fixture = await Sut;

        // Act
        Func<Task> act = () => fixture.Query.ReadAsync(new(fixture.Workspace, size), CancellationToken.None);

        // Assert
        await Assert.That(act).ThrowsExactly<ReviewValidationException>();
    }

    [Test]
    public async Task ImportedPresentation_RetainsValidHighlightsWithoutChangingSourcePlacement()
    {
        // Arrange
        Fixture fixture = await Sut;
        var metadata = """
            {"evidencePresentation":{"primaryCodeExcerptId":"excerpt","highlightedRanges":{"excerpt":[
                {"startLine":-1,"endLine":2},{"startLine":45,"endLine":42},{"startLine":42,"endLine":43}]}}}
            """;
        var evidence = new EvidencePayload(CodeExcerpts: [new(new("source-repository", "commit", "File.cs", "42-43"), "first\r\nsecond", "excerpt")]);
        FindingResponse retained = await ReviewAdapters.FindingService(new Factory(fixture.Path)).RegisterAsync(
            new("imported", "Concern", "Consequence", "owner", "authored-key", "imported", 1, "High", "", fixture.Repository,
                OptionalEvidence: evidence, BlockMetadata: metadata), CancellationToken.None);

        // Act
        Reviews.Contracts.FindingDetail? detail = await fixture.Query.FindFindingAsync(fixture.Workspace, retained.Id, CancellationToken.None);

        // Assert
        await Assert.That(detail!.CurrentRevision.Presentation.PrimaryCodeExcerptId).IsEqualTo("excerpt");
        CodeExcerpt excerpt = await Assert.That(detail.CurrentRevision.Evidence.CodeExcerpts!.Value).HasSingleItem();
        await Assert.That(excerpt.RepositoryKey).IsEqualTo("source-repository");
        await Assert.That(excerpt.SourceLines).IsEqualTo("42-43");
        await Assert.That(excerpt.StartLine).IsEqualTo(42);
        LineRange range = await Assert.That(excerpt.HighlightedRanges).HasSingleItem();
        await Assert.That((range.StartLine, range.EndLine)).IsEqualTo((42, 43));
    }

    private sealed class Fixture(string path, Guid workspace, Guid repository, DbCommandInterceptor? interceptor)
    {
        internal string Path => path;
        internal Guid Workspace => workspace;
        internal Guid Repository => repository;
        internal DateTimeOffset Now { get; } = DateTimeOffset.UtcNow.AddMinutes(5);
        internal IReviewQueryService Query => ReviewAdapters.Query(new Factory(path, interceptor));
        internal IFlagDecisionService Decisions => new FlagDecisionService(ReviewAdapters.Decisions(new Factory(path)), new Clock(Now));
        internal Task<FlagDecisionReceipt> DecideAsync(string id, FlagVerdict verdict) => Decisions.DecideAsync(new(workspace, id, "flag-" + id, verdict, "Decision reviewer"), CancellationToken.None);
        internal async Task RaiseAsync(string id, EvidencePayload? evidence = null) => await ReviewAdapters.Flags(new Factory(path), new Clock(Now)).RegisterAsync(
            new RegisterFlag(id, workspace, repository, "Concern " + id, "Consequence", "Flag raiser", ReviewTestData.Source.Commit, evidence ?? new(new("Evidence author")), Branch: ReviewTestData.Source.Branch), CancellationToken.None);

        internal static async Task<Fixture> CreateAsync(TemporaryDirectory directory, DbCommandInterceptor? interceptor = null)
        {
            var path = System.IO.Path.Combine(directory.Path, "epic.db");
            await Epic.Testing.TestDatabase.CreateAsync(path);
            var workspace = Guid.NewGuid();
            var repository = Guid.NewGuid();
            var organization = Guid.NewGuid().ToString("D");
            await using EpicDbContext db = EpicDbContextFactory.Create(path);
            db.InsertWorkspace(workspace.ToString("D"), organization, "workspace", "Workspace");
            db.InsertRepository(repository.ToString("D"), organization, workspace.ToString("D"), "Local");
            db.InsertCheckout(repository.ToString("D"), workspace.ToString("D"), organization, "Repository", "REPO", null);
            return new(path, workspace, repository, interceptor);
        }
    }

    private sealed class Clock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class Factory(string path, DbCommandInterceptor? interceptor = null) : IDbContextFactory<ReviewsDbContext>
    {
        public ReviewsDbContext CreateDbContext()
        {
            DbContextOptionsBuilder<ReviewsDbContext> options = new DbContextOptionsBuilder<ReviewsDbContext>().UseSqlite(EpicDatabase.ConnectionString(path));
            if (interceptor is not null)
            {
                options.AddInterceptors(interceptor);
            }

            return new(options.Options);
        }
    }

    private sealed class RecordedCommands : DbCommandInterceptor
    {
        internal List<string> Sql { get; } = [];
        public override ValueTask<InterceptionResult<System.Data.Common.DbDataReader>> ReaderExecutingAsync(System.Data.Common.DbCommand command,
            CommandEventData eventData, InterceptionResult<System.Data.Common.DbDataReader> result, CancellationToken cancellationToken = default)
        {
            Sql.Add(command.CommandText);
            return ValueTask.FromResult(result);
        }
    }
}
