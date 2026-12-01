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
using Xunit;
using DomainFinding = Epic.Reviews.Domain.Finding;

namespace Epic.ContractTests;

[Trait("Requirement", "review-workflow")]
public sealed class ReviewWorkflowTests
{
    [Fact]
    public async Task Decision_PreservesThreeActorsAndReturnsOriginalProvenanceOnReplay()
    {
        using var directory = new TemporaryDirectory();
        Fixture fixture = await Fixture.CreateAsync(directory);
        await fixture.RaiseAsync("one");
        FlagDetail? before = await fixture.Query.FindFlagAsync(fixture.Workspace, "one", CancellationToken.None);
        Assert.Equal("Evidence author", before!.Revision.Evidence.Reporter!.DisplayName);
        Assert.Equal("Flag raiser", before.Summary.RaisedBy.Name);

        FlagDecisionReceipt receipt = await fixture.DecideAsync("one", FlagVerdict.Accepted);
        Assert.Equal("Decision reviewer", receipt.DecidedBy);
        Assert.Equal(fixture.Now, receipt.DecidedAt);
        Assert.NotNull(receipt.FindingId);
        FlagDecisionReceipt replay = await fixture.Decisions.DecideAsync(new(fixture.Workspace, "one", "flag-one", FlagVerdict.Accepted, "Retrying reviewer"), CancellationToken.None);
        Assert.Equal(receipt, replay);
        await Assert.ThrowsAsync<FlagDecisionConflictException>(() => fixture.DecideAsync("one", FlagVerdict.Dismissed));
        FlagDetail? flag = await fixture.Query.FindFlagAsync(fixture.Workspace, "one", CancellationToken.None);
        Assert.Equal(receipt, flag!.Summary.Decision);
        Assert.Equal(FlagStatus.Accepted, flag.Summary.Status);
        Assert.Equal("Evidence author", flag.Revision.Evidence.Reporter!.DisplayName);
        Reviews.Contracts.FindingDetail? finding = await fixture.Query.FindFindingAsync(fixture.Workspace, receipt.FindingId!, CancellationToken.None);
        Assert.Equal("Flag raiser", finding!.Summary.RaisedBy!.Name);
        Assert.Equal("Evidence author", finding.CurrentRevision.Evidence.Reporter!.DisplayName);
        Assert.Equal(fixture.Repository, finding.Summary.Scope.RepositoryId);
        Assert.Equal("Repository", finding.CurrentRevision.RepositoryKey);
    }

    [Fact]
    public async Task ConcurrentAcceptance_EstablishesExactlyOneFinding()
    {
        using var directory = new TemporaryDirectory();
        Fixture fixture = await Fixture.CreateAsync(directory);
        await fixture.RaiseAsync("concurrent");
        FlagDecisionReceipt[] receipts = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Task.Run(() => fixture.DecideAsync("concurrent", FlagVerdict.Accepted))));
        Assert.Equal(receipts[0], receipts[1]);
        ReviewSnapshot snapshot = await fixture.Query.ReadAsync(new(fixture.Workspace), CancellationToken.None);
        Assert.Equal(receipts[0].FindingId, Assert.Single(snapshot.Findings.Items).Id);
        Assert.Equal(receipts[0], Assert.Single(snapshot.Flags.Items).Decision);
    }

    [Theory]
    [InlineData(FlagVerdict.Accepted)]
    [InlineData(FlagVerdict.Dismissed)]
    public async Task CancellationAndCommitFailure_LeaveNoPartialDecisionAndAllowRetry(FlagVerdict verdict)
    {
        using var directory = new TemporaryDirectory();
        Fixture fixture = await Fixture.CreateAsync(directory);
        await fixture.RaiseAsync("failure");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => fixture.Decisions.DecideAsync(
            new(fixture.Workspace, "failure", "flag-failure", verdict, "reviewer"), new CancellationToken(true)));
        await using (EpicDbContext db = EpicDbContextFactory.Create(fixture.Path))
        {
            await db.Database.ExecuteSqlRawAsync("""
                CREATE TABLE decision_commit_probe (finding_id TEXT REFERENCES Findings(FindingId) DEFERRABLE INITIALLY DEFERRED);
                CREATE TRIGGER fail_decision_commit AFTER INSERT ON FlagDecisions
                BEGIN INSERT INTO decision_commit_probe VALUES ('absent'); END;
                """);
        }
        ReviewStorageException failure = await Assert.ThrowsAsync<ReviewStorageException>(() => fixture.DecideAsync("failure", verdict));
        Assert.Equal(ReviewStorageFailure.OutcomeUnknown, failure.Failure);
        Assert.IsType<SqliteException>(failure.InnerException);
        ReviewSnapshot unchanged = await fixture.Query.ReadAsync(new(fixture.Workspace), CancellationToken.None);
        Assert.Empty(unchanged.Findings.Items);
        Assert.Equal(FlagStatus.Raised, Assert.Single(unchanged.Flags.Items).Status);
        await using (EpicDbContext db = EpicDbContextFactory.Create(fixture.Path))
        {
            await db.Database.ExecuteSqlRawAsync("DROP TRIGGER fail_decision_commit");
        }

        FlagDecisionReceipt receipt = await fixture.DecideAsync("failure", verdict);
        Assert.Equal(verdict, receipt.Verdict);
        Assert.Equal(verdict == FlagVerdict.Accepted, receipt.FindingId is not null);
        Assert.Equal(receipt, await fixture.DecideAsync("failure", verdict));
    }

    [Fact]
    public async Task ForeignAndUnknownIdentities_CannotReadOrDecideEvidence()
    {
        using var directory = new TemporaryDirectory();
        Fixture fixture = await Fixture.CreateAsync(directory);
        await fixture.RaiseAsync("scoped");
        var foreign = Guid.NewGuid();
        await Assert.ThrowsAsync<FlagNotFoundException>(() => fixture.Decisions.DecideAsync(new(foreign, "scoped", "flag-scoped", FlagVerdict.Accepted, "reviewer"), CancellationToken.None));
        await Assert.ThrowsAsync<FlagNotFoundException>(() => fixture.DecideAsync("absent", FlagVerdict.Accepted));
        Assert.Null(await fixture.Query.FindFlagAsync(foreign, "scoped", CancellationToken.None));
        FlagDecisionReceipt receipt = await fixture.DecideAsync("scoped", FlagVerdict.Accepted);
        Assert.Null(await fixture.Query.FindFindingAsync(foreign, receipt.FindingId!, CancellationToken.None));
    }

    [Fact]
    public async Task Detail_PreservesCanonicalAssessmentExecutionsVerificationAndCapturedCitations()
    {
        using var directory = new TemporaryDirectory();
        Fixture fixture = await Fixture.CreateAsync(directory);
        await fixture.RaiseAsync("evidence", new(
            new("Evidence author", "EA", "subject"),
            [new(new("source-repository", "commit", "Queue.cs", "L42-L45"), "Queue();", "excerpt")],
            "Canonical assessment without imported metadata.", [new("The queue accepts the request.", "excerpt")],
            new("Run the queue.", [new("Reproduced", "Runner", "Exact output")],
                [new("observation", "REPO", "flag-evidence", "source-repository", "commit", "Verified",
                    new("source-repository", "commit", "Queue.cs", "L42-L45"), fixture.Now, fixture.Now, "Verifier", "Precondition", "Scope")]),
            [new("https://example.test/evidence", "Source description", [new("Exact passage", "Source author")])]));
        FlagDetail detail = (await fixture.Query.FindFlagAsync(fixture.Workspace, "evidence", CancellationToken.None))!;
        ReviewEvidence evidence = detail.Revision.Evidence;
        Assert.Equal("Canonical assessment without imported metadata.", evidence.ClaimAssessment);
        Assert.Null(detail.Revision.Presentation.ClaimRationale);
        CodeExcerpt excerpt = Assert.Single(evidence.CodeExcerpts!.Value);
        Assert.Equal("source-repository", excerpt.RepositoryKey);
        Assert.Equal("L42-L45", excerpt.SourceLines);
        Assert.Null(excerpt.StartLine);
        Assert.Equal("Exact output", Assert.Single(evidence.Reproduction!.Runs!.Value).Output);
        VerificationEvidence verification = Assert.Single(evidence.Reproduction.Verification!.Value);
        Assert.Equal("Verifier", verification.SuppliedAuthority);
        Assert.Equal("source-repository", verification.Location!.RepositoryKey);
        Capture capture = Assert.Single(Assert.Single(evidence.Citations!.Value).Captures!.Value);
        Assert.Equal("Exact passage", capture.Passage);
        Assert.Equal("Source author", capture.SuppliedBy);
    }

    [Fact]
    public async Task Detail_KeepsUnknownAndEmptyEvidenceInventoriesDistinct()
    {
        using var directory = new TemporaryDirectory();
        Fixture fixture = await Fixture.CreateAsync(directory);
        await fixture.RaiseAsync("unknown", new(ReproductionReport: new("Plan", null, null)));
        await fixture.RaiseAsync("empty", new(CodeExcerpts: [], ChainOfEvents: [], ReproductionReport: new("Plan", [], []), Citations: []));
        ReviewEvidence unknown = (await fixture.Query.FindFlagAsync(fixture.Workspace, "unknown", CancellationToken.None))!.Revision.Evidence;
        ReviewEvidence empty = (await fixture.Query.FindFlagAsync(fixture.Workspace, "empty", CancellationToken.None))!.Revision.Evidence;
        Assert.Null(unknown.CodeExcerpts);
        Assert.Null(unknown.Reproduction!.Runs);
        Assert.Null(unknown.Reproduction.Verification);
        Assert.Empty(empty.CodeExcerpts!.Value);
        Assert.Empty(empty.Reproduction!.Runs!.Value);
        Assert.Empty(empty.Reproduction.Verification!.Value);
        Assert.Empty(empty.Citations!.Value);
    }

    [Theory]
    [InlineData("42-45", 42)]
    [InlineData("42", 42)]
    [InlineData("L42-L45", null)]
    [InlineData("45-42", null)]
    [InlineData("0", null)]
    [InlineData("999999999999999999", null)]
    public async Task SourceNumbering_RecognizesOnlyExplicitPositiveNumericCoordinates(string lines, int? start)
    {
        using var directory = new TemporaryDirectory();
        Fixture fixture = await Fixture.CreateAsync(directory);
        await fixture.RaiseAsync("lines", new(CodeExcerpts: [new(new("source", "commit", "File.cs", lines), "text", "excerpt")]));
        FlagDetail? detail = await fixture.Query.FindFlagAsync(fixture.Workspace, "lines", CancellationToken.None);
        CodeExcerpt excerpt = Assert.Single(detail!.Revision.Evidence.CodeExcerpts!.Value);
        Assert.Equal(start, excerpt.StartLine);
        Assert.Equal(lines, excerpt.SourceLines);
    }

    [Fact]
    public async Task Overview_PagesBothCollectionsWithoutLoadingReportBlobsAndDetailStillChecksIntegrity()
    {
        using var directory = new TemporaryDirectory();
        var commands = new RecordedCommands();
        Fixture fixture = await Fixture.CreateAsync(directory, commands);
        for (var i = 0; i < 5; i++)
        {
            await fixture.RaiseAsync("page-" + i);
        }

        await fixture.DecideAsync("page-0", FlagVerdict.Accepted);
        await fixture.DecideAsync("page-1", FlagVerdict.Accepted);
        commands.Sql.Clear();
        ReviewSnapshot first = await fixture.Query.ReadAsync(new(fixture.Workspace, 2), CancellationToken.None);
        Assert.Equal(2, first.Findings.Items.Length);
        Assert.Null(first.Findings.NextCursor);
        Assert.Equal(new[] { "page-4", "page-3" }, first.Flags.Items.Select(flag => flag.Id));
        Assert.NotNull(first.Flags.NextCursor);
        Assert.All(commands.Sql, sql => Assert.DoesNotContain("ReportBytes", sql, StringComparison.Ordinal));
        ReviewSnapshot second = await fixture.Query.ReadAsync(new(fixture.Workspace, 2, 0, first.Flags.NextCursor), CancellationToken.None);
        ReviewSnapshot third = await fixture.Query.ReadAsync(new(fixture.Workspace, 2, 0, second.Flags.NextCursor), CancellationToken.None);
        Assert.Empty(second.Findings.Items);
        Assert.Equal(new[] { "page-2", "page-1", "page-0" }, second.Flags.Items.Concat(third.Flags.Items).Select(flag => flag.Id));
        Assert.Null(third.Flags.NextCursor);
        await using (EpicDbContext db = EpicDbContextFactory.Create(fixture.Path))
        {
            await db.Database.ExecuteSqlRawAsync("UPDATE ContentRevisions SET ReportBytes = X'78' WHERE RevisionId = 'flag-page-4'");
        }

        Assert.NotEmpty((await fixture.Query.ReadAsync(new(fixture.Workspace), CancellationToken.None)).Flags.Items);
        ReviewStorageException corrupt = await Assert.ThrowsAsync<ReviewStorageException>(() => fixture.Query.FindFlagAsync(fixture.Workspace, "page-4", CancellationToken.None));
        Assert.Equal(ReviewStorageFailure.Unavailable, corrupt.Failure);
        Assert.IsType<InvalidDataException>(corrupt.InnerException);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Overview_ReadsOnlyTheStoredDocumentsOfTheRequestedPage(bool findingPage)
    {
        using var directory = new TemporaryDirectory();
        Fixture fixture = await Fixture.CreateAsync(directory);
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
        long? nextCursor;
        if (findingPage)
        {
            Assert.Equal("page-4", Assert.Single(newest.Findings.Items).SourceFlagId);
            nextCursor = newest.Findings.NextCursor;
        }
        else
        {
            Assert.Equal("page-4", Assert.Single(newest.Flags.Items).Id);
            nextCursor = newest.Flags.NextCursor;
        }

        Assert.NotNull(nextCursor);
        ReviewStorageException damaged = await Assert.ThrowsAsync<ReviewStorageException>(() => fixture.Query.ReadAsync(
            new(fixture.Workspace, 1, FindingCursor: findingPage ? nextCursor : 0L, FlagCursor: findingPage ? 0L : nextCursor),
            CancellationToken.None));
        Assert.Equal(ReviewStorageFailure.Unavailable, damaged.Failure);
    }

    [Theory]
    [InlineData(false, "Title")]
    [InlineData(false, "ShortDescription")]
    [InlineData(false, "Severity")]
    [InlineData(true, "Title")]
    [InlineData(true, "ShortDescription")]
    [InlineData(true, "Severity")]
    public async Task Detail_RejectsSummaryMetadataThatDiffersFromCanonicalEvidence(bool accepted, string column)
    {
        using var directory = new TemporaryDirectory();
        Fixture fixture = await Fixture.CreateAsync(directory);
        await fixture.RaiseAsync("metadata");
        FlagDecisionReceipt? receipt = accepted ? await fixture.DecideAsync("metadata", FlagVerdict.Accepted) : null;
        await using (EpicDbContext db = EpicDbContextFactory.Create(fixture.Path))
        {
            Assert.Contains(column, new[] { "Title", "ShortDescription", "Severity" });
            var sql = column switch
            {
                "Title" => "UPDATE ContentRevisions SET Title = 'tampered' WHERE RevisionId = 'flag-metadata'",
                "ShortDescription" => "UPDATE ContentRevisions SET ShortDescription = 'tampered' WHERE RevisionId = 'flag-metadata'",
                _ => "UPDATE ContentRevisions SET Severity = 'tampered' WHERE RevisionId = 'flag-metadata'"
            };
            await db.Database.ExecuteSqlRawAsync(sql);
        }

        ReviewStorageException failure = await Assert.ThrowsAsync<ReviewStorageException>(async () =>
        {
            if (receipt is null)
            {
                await fixture.Query.FindFlagAsync(fixture.Workspace, "metadata", CancellationToken.None);
            }
            else
            {
                await fixture.Query.FindFindingAsync(fixture.Workspace, receipt.FindingId!, CancellationToken.None);
            }
        });
        Assert.Equal(ReviewStorageFailure.Unavailable, failure.Failure);
        Assert.IsType<InvalidDataException>(failure.InnerException);
    }

    [Theory]
    [InlineData("initial", "{")]
    [InlineData("initial", "[]")]
    [InlineData("current", "[]")]
    [InlineData("current", "{\"Severity\":[]}")]
    [InlineData("current", "{\"Title\":\"\",\"ShortDescription\":\"Consequence\",\"Severity\":{\"Value\":\"High\"}}")]
    [InlineData("flag", "[]")]
    public async Task Detail_TranslatesMalformedStoredJsonToStorageFailure(string target, string json)
    {
        using var directory = new TemporaryDirectory();
        Fixture fixture = await Fixture.CreateAsync(directory);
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

        ReviewStorageException failure = await Assert.ThrowsAsync<ReviewStorageException>(async () =>
        {
            if (target == "flag")
            {
                await fixture.Query.FindFlagAsync(fixture.Workspace, "json", CancellationToken.None);
            }
            else
            {
                await fixture.Query.FindFindingAsync(fixture.Workspace, receipt.FindingId!, CancellationToken.None);
            }
        });
        Assert.Equal(ReviewStorageFailure.Unavailable, failure.Failure);
        if (json.Contains("Consequence", StringComparison.Ordinal))
        {
            Assert.IsType<InvalidDataException>(failure.InnerException);
        }
        else
        {
            Assert.IsAssignableFrom<System.Text.Json.JsonException>(failure.InnerException);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(101)]
    public async Task Overview_RejectsUnboundedPageSizes(int size)
    {
        using var directory = new TemporaryDirectory();
        Fixture fixture = await Fixture.CreateAsync(directory);
        await Assert.ThrowsAsync<ReviewValidationException>(() => fixture.Query.ReadAsync(new(fixture.Workspace, size), CancellationToken.None));
    }

    [Fact]
    public async Task ImportedPresentation_RetainsValidHighlightsWithoutChangingSourcePlacement()
    {
        using var directory = new TemporaryDirectory();
        Fixture fixture = await Fixture.CreateAsync(directory);
        var metadata = """
            {"evidencePresentation":{"primaryCodeExcerptId":"excerpt","highlightedRanges":{"excerpt":[
                {"startLine":-1,"endLine":2},{"startLine":45,"endLine":42},{"startLine":42,"endLine":43}]}}}
            """;
        var evidence = new EvidencePayload(CodeExcerpts: [new(new("source-repository", "commit", "File.cs", "42-43"), "first\r\nsecond", "excerpt")]);
        FindingResponse retained = await ReviewAdapters.FindingService(new Factory(fixture.Path)).RegisterAsync(
            new("imported", "Concern", "Consequence", "owner", "authored-key", "imported", 1, "High", "", fixture.Repository,
                OptionalEvidence: evidence, BlockMetadata: metadata), CancellationToken.None);
        Reviews.Contracts.FindingDetail? detail = await fixture.Query.FindFindingAsync(fixture.Workspace, retained.Id, CancellationToken.None);
        Assert.Equal("excerpt", detail!.CurrentRevision.Presentation.PrimaryCodeExcerptId);
        CodeExcerpt excerpt = Assert.Single(detail.CurrentRevision.Evidence.CodeExcerpts!.Value);
        Assert.Equal("source-repository", excerpt.RepositoryKey);
        Assert.Equal("42-43", excerpt.SourceLines);
        Assert.Equal(42, excerpt.StartLine);
        LineRange range = Assert.Single(excerpt.HighlightedRanges);
        Assert.Equal((42, 43), (range.StartLine, range.EndLine));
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
            await EpicDatabaseMigrator.ApplyAsync(path);
            var workspace = Guid.NewGuid();
            var repository = Guid.NewGuid();
            var organization = Guid.NewGuid().ToString("D");
            await using EpicDbContext db = EpicDbContextFactory.Create(path);
            db.InsertWorkspace(workspace.ToString("D"), organization, "workspace", "Workspace");
            db.InsertRepository(repository.ToString("D"), organization, "Local");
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
