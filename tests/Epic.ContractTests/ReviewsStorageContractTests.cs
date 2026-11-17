using System.Text;
using Epic.Database.Migrations;
using Epic.Infra.Sqlite;
using Epic.Reviews;
using Epic.Reviews.Contracts;
using Epic.Reviews.Contracts.Comments;
using Epic.Reviews.Contracts.Evidence;
using Epic.Reviews.Contracts.Findings;
using Epic.Reviews.Contracts.Issues;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Reviews.Data.Sql;
using Epic.Reviews.Domain;
using Epic.Reviews.Domain.Flag;
using Epic.Reviews.Domain.PullRequests;
using Epic.Reviews.Findings;
using Epic.Testing;
using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Sql;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using DomainFinding = Epic.Reviews.Domain.Finding;

namespace Epic.ContractTests;

/// <summary>
/// Pins what the Reviews store keeps on disk and how every adapter reports a store it cannot use.
/// </summary>
[Trait("Boundary", "Contract")]
public sealed class ReviewsStorageContractTests
{
    private const string GoldenContent = """{"Title":"Golden title","ShortDescription":"Golden description","Severity":{"Value":"High"},"Reporter":{"DisplayName":"Reporter name","Initials":"RN","ExternalSubject":"subject-1"},"CodeExcerpts":[{"CodeReference":{"RepositoryKey":{"Value":"source-repo"},"Commit":"commit-1","Path":"src/File.cs","Lines":{"Value":"10-12"}},"Text":"line one\r\nline two","Id":"E1"},{"CodeReference":{"RepositoryKey":{"Value":"source-repo"},"Commit":"commit-1","Path":"src/Other.cs","Lines":null},"Text":"other"}],"ClaimAssessment":{"Text":"Assessment text"},"ChainOfEvents":[{"Description":"Step one","CodeExcerptId":"E1"},{"Description":"Step two","CodeExcerptId":null}],"ReproductionReport":{"Plan":"Plan text","ExecutionRuns":[{"Outcome":0,"SuppliedBy":"Runner","Output":"Output \u00E9"},{"Outcome":4,"SuppliedBy":null,"Output":null}],"Verification":[{"Id":{"Value":"obs-1"},"ConcernContentRevisionId":{"Scope":{"RepositoryKey":{"Value":"golden-repo"}},"RevisionId":{"Value":"golden-r1"}},"SourcePin":{"RepositoryKey":{"Value":"source-repo"},"Commit":"commit-1","CodeReference":{"RepositoryKey":{"Value":"source-repo"},"Commit":"commit-1","Path":"src/File.cs","Lines":{"Value":"10-12"}}},"Outcome":{"Value":"Verified"},"RecordedAt":"2026-01-02T03:04:05+01:00","ReproductionDate":null,"SuppliedAuthority":"Verifier","Preconditions":null,"Scope":"Scope text"}]},"Citations":[{"Reference":"https://example.test/doc","Description":"Doc description","Captures":[{"Passage":"Passage text","SuppliedBy":"Capturer"}]},{"Reference":"ref-2","Description":null,"Captures":null}]}""";
    private const string GoldenReference = """{"Scope":{"RepositoryKey":{"Value":"golden-repo"}},"RevisionId":{"Value":"golden-r1"}}""";
    private const string GoldenDigest = "9c9239d6afd5407dc6f942620a650e901d9c2dc76f3e2216abd8ce20a32ae81c";
    private const string GoldenSourceRepository = """{"Provider":"github","Organization":"fork-owner","NativeRepositoryId":"native-2"}""";
    private const string GoldenReceipt = """{"operationKey":"20000000-0000-0000-0000-0000000000cc","findingId":"FINDING","revisionId":"golden-r1","body":"Body","placement":{"path":"src/File.cs","startLine":10,"endLine":11,"sourceRevision":"commit-1"},"status":"Posted","comment":{"pullRequest":{"repository":{"provider":"github","organization":"acme","nativeRepositoryId":"native-1"},"reference":"number:42"},"kind":1,"commentId":"c-1","threadId":"t-1"},"message":null,"postedAt":"2026-01-03T04:05:06+00:00"}""";

    private const string GoldenIssueReceipt = """{"operationKey":"30000000-0000-0000-0000-0000000000dd","findingId":"FINDING","revisionId":"golden-r1","title":"Title","body":"Body","confirmedVisibility":"Internal","status":"Opened","issue":{"repository":{"provider":"github","organization":"acme","nativeRepositoryId":"native-1"},"number":55,"issueId":"6430608264","webUrl":"https://github.com/acme/repo/issues/55"},"message":null,"openedAt":"2026-01-03T04:05:06+00:00"}""";

    private static readonly ProviderRepositoryDto IssueRepository = new("github", "acme", "native-1");
    private static readonly CancellationToken Token = CancellationToken.None;
    private static readonly DateTimeOffset Now = new(2026, 1, 3, 4, 5, 6, TimeSpan.FromHours(2));
    // The repository the frozen fingerprint vector was computed for; the fingerprint covers the repository identity.
    private static readonly Guid GoldenRepository = new("10000000-0000-0000-0000-0000000000aa");

    [Fact, Trait("Requirement", "review-stored-formats")]
    public async Task RegisterAsync_FullEvidence_StoresTheFrozenDocumentsAndColumns()
    {
        using var directory = new TemporaryDirectory();
        Store store = await Store.CreateAsync(directory);

        FindingResponse registered = await store.Findings.RegisterAsync(Golden(), Token);

        Assert.Equal(GoldenContent, await store.ScalarAsync<string>("SELECT ContentJson AS Value FROM ContentRevisions WHERE RevisionId = 'golden-r1'"));
        Assert.Equal(GoldenReference, await store.ScalarAsync<string>("SELECT ReferenceJson AS Value FROM ContentRevisions WHERE RevisionId = 'golden-r1'"));
        Assert.Equal(GoldenDigest, await store.ScalarAsync<string>("SELECT DigestSha256 AS Value FROM ContentRevisions WHERE RevisionId = 'golden-r1'"));
        Assert.Equal("23205265706F72740D0A4C696E650D0A", await store.ScalarAsync<string>("SELECT hex(ReportBytes) AS Value FROM ContentRevisions WHERE RevisionId = 'golden-r1'"));
        Assert.Equal("golden-repo|Golden title|Golden description|High|1|{\"k\":1}", await store.ScalarAsync<string>(
            "SELECT RepositoryKey || '|' || Title || '|' || ShortDescription || '|' || Severity || '|' || EvidenceSchemaVersion || '|' || BlockMetadata AS Value FROM ContentRevisions WHERE RevisionId = 'golden-r1'"));
        Assert.Equal(GoldenSourceRepository, await store.ScalarAsync<string>("SELECT SourceRepository AS Value FROM PullRequests"));
        Assert.Equal("number:42|github|acme|native-1|42|https://example.test/pr/42", await store.ScalarAsync<string>(
            "SELECT ProviderPrKey || '|' || Provider || '|' || ProviderOrganization || '|' || NativeRepositoryId || '|' || Number || '|' || WebUrl AS Value FROM PullRequests"));
        Assert.Equal("FC7903AF79B0B34BD610A36CD53BE7AA4CBF20D974E419F4FEE235859F2B31C0", await store.ScalarAsync<string>(
            "SELECT hex(RequestFingerprint) AS Value FROM FindingRegistrationReceipts WHERE OperationKey = 'golden-operation'"));
        Assert.Equal("golden-owner||golden-r1|golden-r1|0|639030027060000000|120|639030027060000000|120", await store.ScalarAsync<string>(
            "SELECT OwnerReference || '|' || SourceFlagId || '|' || InitialRevisionId || '|' || CurrentRevisionId || '|' || Version || '|' || CreatedUtcTicks || '|' || CreatedOffsetMinutes || '|' || UpdatedUtcTicks || '|' || UpdatedOffsetMinutes AS Value FROM Findings"));
        Assert.True(Now.EqualsExact(registered.RegisteredAt));
    }

    [Fact, Trait("Requirement", "review-stored-formats")]
    public async Task GetAsync_RowWrittenByAnEarlierBuild_IsReadBackUnchanged()
    {
        using var directory = new TemporaryDirectory();
        Store store = await Store.CreateAsync(directory);
        FindingResponse registered = await store.Findings.RegisterAsync(Golden(), Token);
        // The literals are what earlier builds stored. Writing them back proves the reader accepts that exact text.
        await store.ExecuteAsync($"UPDATE ContentRevisions SET ContentJson = {GoldenContent}, ReferenceJson = {GoldenReference} WHERE RevisionId = 'golden-r1'");
        await store.ExecuteAsync($"UPDATE PullRequests SET SourceRepository = {GoldenSourceRepository}");

        FindingDetailResponse detail = (await store.Findings.GetAsync(registered.Id, Token))!.Detail!;

        Assert.Equal(GoldenDigest, detail.CurrentRevision.Digest);
        Assert.Equal(Golden().OptionalEvidence!.Reporter, detail.CurrentRevision.OptionalEvidence.Reporter);
        Assert.Equal(new[] { "E1", null }, detail.CurrentRevision.OptionalEvidence.CodeExcerpts!.Select(excerpt => excerpt.Id));
        Assert.Equal(new[] { "Reproduced", "NotRun" }, detail.CurrentRevision.OptionalEvidence.ReproductionReport!.ExecutionRuns!.Select(run => run.Outcome));
        Assert.Equal(new PullRequestRepositoryPayload("github", "fork-owner", "native-2"), detail.PullRequest!.SourceRepository);
        ReviewSnapshot snapshot = await store.Query.ReadAsync(new ReviewQuery(CatalogSeed.Workspace), Token);
        Assert.Equal(new Epic.Reviews.Contracts.Reporter("Reporter name", "RN", "subject-1"), Assert.Single(snapshot.Findings.Items).Revision.Reporter);
    }

    [Fact, Trait("Requirement", "review-stored-formats")]
    public async Task Decision_AcceptedFlag_StoresTheFrozenReferenceAndProvenance()
    {
        using var directory = new TemporaryDirectory();
        Store store = await Store.CreateAsync(directory);
        await store.Flags.RegisterAsync(new RegisterFlag("golden-flag", CatalogSeed.Workspace, CatalogSeed.Repository, "Flag title", "Flag description",
            "Raiser", new EvidencePayload(new("Flag reporter")), SeverityLevel.Low, "Flag report\nsecond line"), Token);

        FlagDecisionReceipt receipt = await store.Decisions.DecideAsync(new DecideFlag(CatalogSeed.Workspace, "golden-flag", "flag-golden-flag", FlagVerdict.Accepted, "Decider"), Token);

        Assert.Equal("""{"Scope":{"RepositoryKey":{"Value":"fixture-0001"}},"RevisionId":{"Value":"flag-golden-flag"}}""",
            await store.ScalarAsync<string>("SELECT AcceptedRevisionJson AS Value FROM FlagDecisions"));
        Assert.Equal("Accepted|flag-decision:golden-flag|Decider|flag-golden-flag|flag-golden-flag|639030027060000000|120", await store.ScalarAsync<string>(
            "SELECT Outcome || '|' || OperationKey || '|' || DecidedBy || '|' || ReviewedRevisionId || '|' || FindingInitialRevisionId || '|' || DecidedUtcTicks || '|' || DecidedOffsetMinutes AS Value FROM FlagDecisions"));
        Assert.Equal("Accepted|Raiser|639030027060000000|120|flag-golden-flag|" + CatalogSeed.Workspace.ToString("D"), await store.ScalarAsync<string>(
            "SELECT State || '|' || RaisedBy || '|' || RaisedUtcTicks || '|' || RaisedOffsetMinutes || '|' || RevisionId || '|' || OwnerReference AS Value FROM Flags"));
        Assert.Equal("466C6167207265706F72740D0A7365636F6E64206C696E65", await store.ScalarAsync<string>("SELECT hex(ReportBytes) AS Value FROM ContentRevisions WHERE RevisionId = 'flag-golden-flag'"));
        Assert.Equal(receipt.FindingId, await store.ScalarAsync<string>("SELECT FindingId AS Value FROM Findings WHERE SourceFlagId = 'golden-flag'"));
    }

    [Fact, Trait("Requirement", "review-stored-formats")]
    public async Task CompleteAsync_PostedComment_StoresTheFrozenReceiptAndReadsItBack()
    {
        using var directory = new TemporaryDirectory();
        Store store = await Store.CreateAsync(directory);
        FindingResponse registered = await store.Findings.RegisterAsync(Golden(), Token);
        var locator = new PullRequestLocatorDto(new ProviderRepositoryDto("github", "acme", "native-1"), "number:42");
        var command = new PostFindingComment(CatalogSeed.Workspace, registered.Id, "golden-r1", new Guid("20000000-0000-0000-0000-0000000000cc"),
            "Body", new CommentAnchorDto("src/File.cs", 10, 11, "commit-1"));
        FindingCommentClaim claim = await store.Publications.ClaimAsync(command, RegistrationFingerprint.ForComment(command, locator), Token);
        FindingCommentReceipt posted = claim.Receipt with
        {
            Status = FindingCommentStatus.Posted,
            Comment = new CommentReferenceDto(locator, CommentKind.File, "c-1", "t-1"),
            Message = null,
            PostedAt = new DateTimeOffset(2026, 1, 3, 4, 5, 6, TimeSpan.Zero)
        };

        await store.Publications.CompleteAsync(posted, Token);

        Assert.True(claim.Dispatch);
        Assert.Equal(GoldenReceipt.Replace("FINDING", registered.Id, StringComparison.Ordinal), await store.ScalarAsync<string>("SELECT ReceiptJson AS Value FROM FindingCommentPublications"));
        FindingCommentClaim replay = await store.Publications.ClaimAsync(command, RegistrationFingerprint.ForComment(command, locator), Token);
        Assert.False(replay.Dispatch);
        Assert.Equal(posted, replay.Receipt);
        FindingDetail detail = (await store.Query.FindFindingAsync(CatalogSeed.Workspace, registered.Id, Token))!;
        Assert.Equal(posted, Assert.Single(detail.Comments));
        Assert.True(detail.Summary.HasPostedComment);
    }

    [Fact, Trait("Requirement", "review-storage-failures")]
    public async Task ClaimAsync_SameOperationKeyWithOtherContent_ReportsConflict()
    {
        using var directory = new TemporaryDirectory();
        Store store = await Store.CreateAsync(directory);
        FindingResponse registered = await store.Findings.RegisterAsync(Golden(), Token);
        var locator = new PullRequestLocatorDto(new ProviderRepositoryDto("github", "acme", "native-1"), "number:42");
        var command = new PostFindingComment(CatalogSeed.Workspace, registered.Id, "golden-r1", Guid.NewGuid(), "Body");
        await store.Publications.ClaimAsync(command, RegistrationFingerprint.ForComment(command, locator), Token);
        PostFindingComment other = command with { Body = "Other body" };

        ReviewConflictException error = await Assert.ThrowsAsync<ReviewConflictException>(() =>
            store.Publications.ClaimAsync(other, RegistrationFingerprint.ForComment(other, locator), Token));

        Assert.Contains("different content or placement", error.Message, StringComparison.Ordinal);
    }

    [Fact, Trait("Requirement", "review-stored-formats")]
    public async Task CompleteAsync_OpenedIssue_StoresTheFrozenReceiptAndReadsItBack()
    {
        using var directory = new TemporaryDirectory();
        Store store = await Store.CreateAsync(directory);
        FindingResponse registered = await store.Findings.RegisterAsync(Golden(), Token);
        var command = new OpenFindingIssue(CatalogSeed.Workspace, registered.Id, "golden-r1", new Guid("30000000-0000-0000-0000-0000000000dd"),
            "Title", "Body", RepositoryVisibility.Internal);
        byte[] fingerprint = RegistrationFingerprint.ForIssue(command, IssueRepository);
        FindingIssueClaim claim = await store.Issues.ClaimAsync(command, fingerprint, Token);
        FindingIssueReceipt opened = claim.Receipt with
        {
            Status = FindingIssueStatus.Opened,
            Issue = new IssueReferenceDto(IssueRepository, 55, "6430608264", new Uri("https://github.com/acme/repo/issues/55")),
            Message = null,
            OpenedAt = new DateTimeOffset(2026, 1, 3, 4, 5, 6, TimeSpan.Zero)
        };

        await store.Issues.CompleteAsync(opened, Token);

        Assert.True(claim.Dispatch);
        Assert.Equal(FindingIssueStatus.Uncertain, claim.Receipt.Status);
        Assert.Equal(GoldenIssueReceipt.Replace("FINDING", registered.Id, StringComparison.Ordinal),
            await store.ScalarAsync<string>("SELECT ReceiptJson AS Value FROM FindingIssuePublications"));
        Assert.Equal("Opened", await store.ScalarAsync<string>("SELECT Status AS Value FROM FindingIssuePublications"));
        FindingIssueClaim replay = await store.Issues.ClaimAsync(command, fingerprint, Token);
        Assert.False(replay.Dispatch);
        Assert.Equal(opened, replay.Receipt);
        FindingDetail detail = (await store.Query.FindFindingAsync(CatalogSeed.Workspace, registered.Id, Token))!;
        Assert.Equal(opened, Assert.Single(detail.Issues));
        Assert.True(detail.Summary.HasOpenedIssue);
        ReviewSnapshot inventory = await store.Query.ReadAsync(new ReviewQuery(CatalogSeed.Workspace), Token);
        Assert.True(Assert.Single(inventory.Findings.Items).HasOpenedIssue);
    }

    [Fact, Trait("Requirement", "review-storage-failures")]
    public async Task ClaimAsync_IssueKeyWithOtherContent_ReportsConflict()
    {
        using var directory = new TemporaryDirectory();
        Store store = await Store.CreateAsync(directory);
        FindingResponse registered = await store.Findings.RegisterAsync(Golden(), Token);
        var command = new OpenFindingIssue(CatalogSeed.Workspace, registered.Id, "golden-r1", Guid.NewGuid(), "Title", "Body", RepositoryVisibility.Private);
        await store.Issues.ClaimAsync(command, RegistrationFingerprint.ForIssue(command, IssueRepository), Token);
        OpenFindingIssue other = command with { ConfirmedVisibility = RepositoryVisibility.Public };

        ReviewConflictException error = await Assert.ThrowsAsync<ReviewConflictException>(() =>
            store.Issues.ClaimAsync(other, RegistrationFingerprint.ForIssue(other, IssueRepository), Token));

        Assert.Contains("different issue", error.Message, StringComparison.Ordinal);
    }

    [Fact, Trait("Requirement", "finding-issue-publication")]
    public async Task ClaimAsync_RejectedIssue_MayBeClaimedAgainAndAnUncertainOneMayNot()
    {
        using var directory = new TemporaryDirectory();
        Store store = await Store.CreateAsync(directory);
        FindingResponse registered = await store.Findings.RegisterAsync(Golden(), Token);
        var command = new OpenFindingIssue(CatalogSeed.Workspace, registered.Id, "golden-r1", Guid.NewGuid(), "Title", "Body", RepositoryVisibility.Private);
        byte[] fingerprint = RegistrationFingerprint.ForIssue(command, IssueRepository);
        FindingIssueClaim first = await store.Issues.ClaimAsync(command, fingerprint, Token);

        FindingIssueClaim whileUncertain = await store.Issues.ClaimAsync(command, fingerprint, Token);
        await store.Issues.CompleteAsync(first.Receipt with { Status = FindingIssueStatus.Rejected, Message = "Refused." }, Token);
        FindingIssueClaim afterRejection = await store.Issues.ClaimAsync(command, fingerprint, Token);

        Assert.False(whileUncertain.Dispatch);
        Assert.Equal(FindingIssueStatus.Uncertain, whileUncertain.Receipt.Status);
        Assert.True(afterRejection.Dispatch);
    }

    [Fact, Trait("Requirement", "finding-issue-publication")]
    public async Task ClaimAsync_FindingWithAnOpenedIssue_AdmitsNoOtherKeyAndTheStoreKeepsOneOpenedIssue()
    {
        using var directory = new TemporaryDirectory();
        Store store = await Store.CreateAsync(directory);
        FindingResponse registered = await store.Findings.RegisterAsync(Golden(), Token);
        var first = new OpenFindingIssue(CatalogSeed.Workspace, registered.Id, "golden-r1", Guid.NewGuid(), "Title", "Body", RepositoryVisibility.Private);
        OpenFindingIssue second = first with { OperationKey = Guid.NewGuid() };
        var reference = new IssueReferenceDto(IssueRepository, 55, "6430608264", new Uri("https://github.com/acme/repo/issues/55"));
        FindingIssueClaim firstClaim = await store.Issues.ClaimAsync(first, RegistrationFingerprint.ForIssue(first, IssueRepository), Token);
        // Both attempts are in flight before either one has an outcome.
        FindingIssueClaim secondClaim = await store.Issues.ClaimAsync(second, RegistrationFingerprint.ForIssue(second, IssueRepository), Token);
        await store.Issues.CompleteAsync(firstClaim.Receipt with { Status = FindingIssueStatus.Opened, Issue = reference, Message = null, OpenedAt = Now }, Token);

        ReviewStorageException raced = await Assert.ThrowsAsync<ReviewStorageException>(() => store.Issues.CompleteAsync(
            secondClaim.Receipt with { Status = FindingIssueStatus.Opened, Issue = reference with { Number = 56 }, Message = null, OpenedAt = Now }, Token));
        OpenFindingIssue third = first with { OperationKey = Guid.NewGuid() };
        ReviewConflictException refused = await Assert.ThrowsAsync<ReviewConflictException>(() =>
            store.Issues.ClaimAsync(third, RegistrationFingerprint.ForIssue(third, IssueRepository), Token));

        Assert.NotNull(raced);
        Assert.Contains("already has an issue", refused.Message, StringComparison.Ordinal);
        Assert.Equal(1L, await store.ScalarAsync<long>("SELECT COUNT(*) AS Value FROM FindingIssuePublications WHERE Status = 'Opened'"));
    }

    [Fact, Trait("Requirement", "finding-comment-publication")]
    public async Task FindTargetAsync_ReadsRevisionsAndPullRequestOnlyWithinTheWorkspace()
    {
        using var directory = new TemporaryDirectory();
        Store store = await Store.CreateAsync(directory);
        FindingResponse registered = await store.Findings.RegisterAsync(Golden(), Token);
        FindingResponse withoutPullRequest = await store.Findings.RegisterAsync(Golden() with { OperationKey = "other", RevisionId = "golden-r2", PullRequest = null }, Token);

        FindingPublicationTarget target = (await store.Targets.FindTargetAsync(CatalogSeed.Workspace, new FindingId(registered.Id), Token))!;

        Assert.Equal(GoldenRepository, target.RepositoryId);
        Assert.Equal(GoldenDigest, target.CurrentRevision.Digest);
        Assert.Same(target.InitialRevision, target.CurrentRevision);
        Assert.Equal(new PullRequestIdentity(new PullRequestRepository("github", "acme", "native-1"), "number:42"), target.PullRequest);
        Assert.Null((await store.Targets.FindTargetAsync(CatalogSeed.Workspace, new FindingId(withoutPullRequest.Id), Token))!.PullRequest);
        Assert.Null(await store.Targets.FindTargetAsync(Guid.NewGuid(), new FindingId(registered.Id), Token));
        Assert.Null(await store.Targets.FindTargetAsync(CatalogSeed.Workspace, new FindingId("absent"), Token));
    }

    [Fact, Trait("Requirement", "review-storage-failures")]
    public async Task GetAsync_StoredNoteOutsideTheLifetimeOfItsFinding_IsAStorageFailureNotInvalidInput()
    {
        using var directory = new TemporaryDirectory();
        Store store = await Store.CreateAsync(directory);
        FindingResponse registered = await store.Findings.RegisterAsync(Golden(), Token);
        await store.ExecuteAsync($"""
            INSERT INTO FindingNotes (FindingId, NoteId, Ordinal, Body, CreatedAt, UpdatedAt, PlacementJson)
            VALUES ({registered.Id}, 'note-1', 0, 'Written before the Finding existed.', '2020-01-01 00:00:00+00:00', '2020-01-01 00:00:00+00:00', NULL)
            """);

        ReviewStorageException error = await Assert.ThrowsAsync<ReviewStorageException>(() => store.Findings.GetAsync(registered.Id, Token).AsTask());

        Assert.Equal(ReviewStorageFailure.Unavailable, error.Failure);
        Assert.IsType<InvalidDataException>(error.InnerException);
        Assert.IsAssignableFrom<ArgumentException>(error.InnerException.InnerException);
    }

    [Fact, Trait("Requirement", "review-storage-failures")]
    public async Task EveryAdapter_StoreWithoutSchema_ReportsTheStoreAsUnavailable()
    {
        using var directory = new TemporaryDirectory();
        Store store = await Store.CreateAsync(directory, migrate: false);
        var locator = new PullRequestLocatorDto(new ProviderRepositoryDto("github", "acme", "native-1"), "number:42");
        var command = new PostFindingComment(CatalogSeed.Workspace, "finding", "revision", Guid.NewGuid(), "Body");
        var receipt = new FindingCommentReceipt(command.OperationKey, "finding", "revision", "Body", null, FindingCommentStatus.Rejected, null, "Refused.", null);
        var issue = new OpenFindingIssue(CatalogSeed.Workspace, "finding", "revision", Guid.NewGuid(), "Title", "Body", RepositoryVisibility.Private);
        var issueReceipt = new FindingIssueReceipt(issue.OperationKey, "finding", "revision", "Title", "Body", RepositoryVisibility.Private,
            FindingIssueStatus.Rejected, null, "Refused.", null);
        var operations = new Dictionary<string, Func<Task>>
        {
            ["issue claim"] = () => store.Issues.ClaimAsync(issue, RegistrationFingerprint.ForIssue(issue, IssueRepository), Token),
            ["issue completion"] = () => store.Issues.CompleteAsync(issueReceipt, Token),
            ["review list"] = () => store.Reviews.ListAsync(CatalogSeed.Workspace, Token),
            ["review membership"] = () => store.Reviews.IsRetainedAsync(CatalogSeed.Workspace, CatalogSeed.Repository, locator, Token),
            ["comment target"] = () => store.Targets.FindTargetAsync(CatalogSeed.Workspace, new FindingId("finding"), Token),
            ["comment claim"] = () => store.Publications.ClaimAsync(command, RegistrationFingerprint.ForComment(command, locator), Token),
            ["comment completion"] = () => store.Publications.CompleteAsync(receipt, Token),
            ["finding read"] = () => store.FindingStorage.FindAsync("finding", Token),
            ["finding query"] = () => store.FindingStorage.QueryAsync(null, Token),
            ["finding registration"] = () => store.FindingStorage.BeginRegistrationAsync(new OperationKey("operation"), CatalogSeed.Repository, Token),
            ["flag write"] = () => store.FlagStorage.BeginAsync(new FlagId("flag"), Token),
            ["flag decision"] = () => store.DecisionStorage.BeginAsync(CatalogSeed.Workspace, new FlagId("flag"), Token),
            ["inventory"] = () => store.Query.ReadAsync(new ReviewQuery(CatalogSeed.Workspace), Token),
            ["finding detail"] = () => store.Query.FindFindingAsync(CatalogSeed.Workspace, "finding", Token),
            ["flag detail"] = () => store.Query.FindFlagAsync(CatalogSeed.Workspace, "flag", Token)
        };

        var escaped = new List<string>();
        foreach ((string name, Func<Task> operation) in operations)
        {
            Exception? error = await Record.ExceptionAsync(operation);
            if (error is not ReviewStorageException { Failure: ReviewStorageFailure.Unavailable, InnerException: SqliteException } failure
                || failure.Message.Contains(directory.Path, StringComparison.Ordinal))
            {
                escaped.Add($"{name}: {error?.GetType().Name ?? "no failure"}");
            }
        }

        Assert.Empty(escaped);
    }

    [Fact, Trait("Requirement", "review-storage-failures")]
    public async Task CompleteAsync_ClaimThatDoesNotExist_ReportsTheStoreAsInvalid()
    {
        using var directory = new TemporaryDirectory();
        Store store = await Store.CreateAsync(directory);
        var receipt = new FindingCommentReceipt(Guid.NewGuid(), "finding", "revision", "Body", null, FindingCommentStatus.Rejected, null, "Refused.", null);

        ReviewStorageException error = await Assert.ThrowsAsync<ReviewStorageException>(() => store.Publications.CompleteAsync(receipt, Token));

        Assert.Equal(ReviewStorageFailure.Unavailable, error.Failure);
        Assert.IsType<InvalidDataException>(error.InnerException);
    }

    [Theory, Trait("Requirement", "finding-query-unicode")]
    [InlineData("Éclair", "éCLAIR", 1L)]
    [InlineData("Éclair", "eclair", 0L)]
    [InlineData("100%_done", "%_", 1L)]
    public async Task SearchFunction_IsAvailableOnEveryConnectionAReviewsContextOpens(string value, string term, long expected)
    {
        using var directory = new TemporaryDirectory();
        Store store = await Store.CreateAsync(directory);
        // No query of the adapters has run on these connections; the function must exist anyway.
        await using ReviewsDbContext first = store.CreateContext();
        await using ReviewsDbContext second = store.CreateContext();

        Assert.Equal(expected, await first.Database.SqlQuery<long>($"SELECT epic_contains({value}, {term}) AS Value").SingleAsync(Token));
        Assert.Equal(expected, await second.Database.SqlQuery<long>($"SELECT epic_contains({value}, {term}) AS Value").SingleAsync(Token));
    }

    [Fact, Trait("Requirement", "labs-workspace-pull-requests")]
    public async Task IsRetainedAsync_AnswersForOneReviewWithoutListingTheWorkspace()
    {
        using var directory = new TemporaryDirectory();
        Store store = await Store.CreateAsync(directory);
        var target = new PullRequestRepository("github", "acme", "native-1");
        var pullRequest = new PullRequest(target, 42, null, null, null, null, "Change", "open", false, null, null, null, null, Now);
        var locator = new PullRequestLocatorDto(new ProviderRepositoryDto("github", "acme", "native-1"), "number:42");
        Assert.False(await store.Reviews.IsRetainedAsync(CatalogSeed.Workspace, CatalogSeed.Repository, locator, Token));

        await store.Reviews.RetainAsync(CatalogSeed.Workspace, CatalogSeed.Repository, pullRequest, Token);

        Assert.True(await store.Reviews.IsRetainedAsync(CatalogSeed.Workspace, CatalogSeed.Repository, locator, Token));
        Assert.False(await store.Reviews.IsRetainedAsync(CatalogSeed.Workspace, CatalogSeed.Repository, locator with { Reference = "number:43" }, Token));
        Assert.False(await store.Reviews.IsRetainedAsync(CatalogSeed.Workspace, Guid.NewGuid(), locator, Token));
        Assert.False(await store.Reviews.IsRetainedAsync(Guid.NewGuid(), CatalogSeed.Repository, locator, Token));
        Assert.Equal(new PullRequestReviewReference(CatalogSeed.Repository, locator), Assert.Single(await store.Reviews.ListAsync(CatalogSeed.Workspace, Token)));
    }

    [Fact, Trait("Requirement", "review-stored-formats")]
    public async Task FlagStates_AreStoredUnderTheirFrozenNames()
    {
        using var directory = new TemporaryDirectory();
        Store store = await Store.CreateAsync(directory);
        await store.Flags.RegisterAsync(Flag("raised-flag"), Token);
        await store.Flags.RegisterAsync(Flag("dismissed-flag"), Token);

        await store.Decisions.DecideAsync(new DecideFlag(CatalogSeed.Workspace, "dismissed-flag", "flag-dismissed-flag", FlagVerdict.Dismissed, "Decider"), Token);

        Assert.Equal("Raised", await store.ScalarAsync<string>("SELECT State AS Value FROM Flags WHERE FlagId = 'raised-flag'"));
        Assert.Equal("Dismissed", await store.ScalarAsync<string>("SELECT State AS Value FROM Flags WHERE FlagId = 'dismissed-flag'"));
        Assert.Equal("Dismissed", await store.ScalarAsync<string>("SELECT Outcome AS Value FROM FlagDecisions WHERE FlagId = 'dismissed-flag'"));
        ReviewSnapshot snapshot = await store.Query.ReadAsync(new ReviewQuery(CatalogSeed.Workspace), Token);
        Assert.Equal([FlagStatus.Dismissed, FlagStatus.Raised], snapshot.Flags.Items.Select(flag => flag.Status));
    }

    [Fact, Trait("Requirement", "review-storage-failures")]
    public async Task FindFlagAsync_StoredStateOutsideTheFrozenNames_IsAStorageFailure()
    {
        using var directory = new TemporaryDirectory();
        Store store = await Store.CreateAsync(directory);
        await store.Flags.RegisterAsync(Flag("cased-flag"), Token);
        await store.ExecuteAsync($"UPDATE Flags SET State = 'raised'");

        ReviewStorageException error = await Assert.ThrowsAsync<ReviewStorageException>(() => store.Query.FindFlagAsync(CatalogSeed.Workspace, "cased-flag", Token));

        Assert.Equal(ReviewStorageFailure.Unavailable, error.Failure);
        Assert.IsType<InvalidDataException>(error.InnerException);
    }

    [Fact, Trait("Requirement", "review-storage-failures")]
    public async Task FindFindingAsync_StoredCommentStatusOutsideTheFrozenNames_IsAStorageFailure()
    {
        using var directory = new TemporaryDirectory();
        Store store = await Store.CreateAsync(directory);
        FindingResponse registered = await store.Findings.RegisterAsync(Golden(), Token);
        var locator = new PullRequestLocatorDto(new ProviderRepositoryDto("github", "acme", "native-1"), "number:42");
        var command = new PostFindingComment(CatalogSeed.Workspace, registered.Id, "golden-r1", Guid.NewGuid(), "Body");
        await store.Publications.ClaimAsync(command, RegistrationFingerprint.ForComment(command, locator), Token);
        // The check constraint is off for this connection only, the way a damaged file gets past it.
        await store.ExecuteAsync($"PRAGMA ignore_check_constraints = ON; UPDATE FindingCommentPublications SET Status = 'uncertain'");

        ReviewStorageException error = await Assert.ThrowsAsync<ReviewStorageException>(() => store.Query.FindFindingAsync(CatalogSeed.Workspace, registered.Id, Token));

        Assert.Equal(ReviewStorageFailure.Unavailable, error.Failure);
        Assert.IsType<InvalidDataException>(error.InnerException);
    }

    [Fact, Trait("Requirement", "review-stored-formats")]
    public async Task Publication_StoresItsStatusUnderTheFrozenNamesInTheColumnAndInTheReceipt()
    {
        const string StoredStatus = "SELECT Status || '|' || json_extract(ReceiptJson, '$.status') AS Value FROM FindingCommentPublications";
        using var directory = new TemporaryDirectory();
        Store store = await Store.CreateAsync(directory);
        FindingResponse registered = await store.Findings.RegisterAsync(Golden(), Token);
        var locator = new PullRequestLocatorDto(new ProviderRepositoryDto("github", "acme", "native-1"), "number:42");
        var command = new PostFindingComment(CatalogSeed.Workspace, registered.Id, "golden-r1", Guid.NewGuid(), "Body");
        byte[] fingerprint = RegistrationFingerprint.ForComment(command, locator);

        FindingCommentClaim claim = await store.Publications.ClaimAsync(command, fingerprint, Token);
        Assert.Equal("Uncertain|Uncertain", await store.ScalarAsync<string>(StoredStatus));

        await store.Publications.CompleteAsync(claim.Receipt with { Status = FindingCommentStatus.Rejected, Message = "Refused." }, Token);
        Assert.Equal("Rejected|Rejected", await store.ScalarAsync<string>(StoredStatus));

        FindingCommentClaim retry = await store.Publications.ClaimAsync(command, fingerprint, Token);
        await store.Publications.CompleteAsync(retry.Receipt with
        {
            Status = FindingCommentStatus.Posted,
            Comment = new CommentReferenceDto(locator, CommentKind.General, "c-1", "t-1"),
            Message = null,
            PostedAt = Now
        }, Token);
        Assert.Equal("Posted|Posted", await store.ScalarAsync<string>(StoredStatus));
    }

    [Fact, Trait("Requirement", "finding-comment-publication")]
    public async Task CompleteAsync_ReceiptThatIsAlreadyPosted_IsNotReplacedByALaterCompletion()
    {
        using var directory = new TemporaryDirectory();
        Store store = await Store.CreateAsync(directory);
        FindingResponse registered = await store.Findings.RegisterAsync(Golden(), Token);
        var locator = new PullRequestLocatorDto(new ProviderRepositoryDto("github", "acme", "native-1"), "number:42");
        var command = new PostFindingComment(CatalogSeed.Workspace, registered.Id, "golden-r1", Guid.NewGuid(), "Body");
        FindingCommentClaim claim = await store.Publications.ClaimAsync(command, RegistrationFingerprint.ForComment(command, locator), Token);
        FindingCommentReceipt posted = claim.Receipt with
        {
            Status = FindingCommentStatus.Posted,
            Comment = new CommentReferenceDto(locator, CommentKind.General, "c-1", "t-1"),
            Message = null,
            PostedAt = Now
        };
        await store.Publications.CompleteAsync(posted, Token);

        FindingCommentReceipt retained = await store.Publications.CompleteAsync(
            claim.Receipt with { Status = FindingCommentStatus.Rejected, Message = "Late refusal." }, Token);

        Assert.Equal(posted, retained);
        Assert.Equal("Posted", await store.ScalarAsync<string>("SELECT Status AS Value FROM FindingCommentPublications"));
    }

    [Fact, Trait("Requirement", "finding-comment-publication")]
    public async Task ClaimAsync_CommitThatFails_ReportsTheOutcomeAsUnknownAndStoresNoClaim()
    {
        using var directory = new TemporaryDirectory();
        Store store = await Store.CreateAsync(directory);
        FindingResponse registered = await store.Findings.RegisterAsync(Golden(), Token);
        var locator = new PullRequestLocatorDto(new ProviderRepositoryDto("github", "acme", "native-1"), "number:42");
        var command = new PostFindingComment(CatalogSeed.Workspace, registered.Id, "golden-r1", Guid.NewGuid(), "Body");
        // A deferred foreign key that a trigger violates makes the commit itself fail, after every statement succeeded.
        await store.ExecuteAsync($"""
            CREATE TABLE commit_probe (finding_id TEXT REFERENCES Findings(FindingId) DEFERRABLE INITIALLY DEFERRED);
            CREATE TRIGGER fail_commit AFTER INSERT ON FindingCommentPublications
            BEGIN
                INSERT INTO commit_probe VALUES ('absent');
            END;
            """);

        ReviewStorageException error = await Assert.ThrowsAsync<ReviewStorageException>(() =>
            store.Publications.ClaimAsync(command, RegistrationFingerprint.ForComment(command, locator), Token));

        Assert.Equal(ReviewStorageFailure.OutcomeUnknown, error.Failure);
        Assert.Equal(0, await store.ScalarAsync<int>("SELECT count(*) AS Value FROM FindingCommentPublications"));
    }

    [Fact, Trait("Requirement", "finding-comment-publication")]
    public async Task CompleteAsync_CommitThatFails_ReportsTheOutcomeAsUnknownAndKeepsTheClaim()
    {
        using var directory = new TemporaryDirectory();
        Store store = await Store.CreateAsync(directory);
        FindingResponse registered = await store.Findings.RegisterAsync(Golden(), Token);
        var locator = new PullRequestLocatorDto(new ProviderRepositoryDto("github", "acme", "native-1"), "number:42");
        var command = new PostFindingComment(CatalogSeed.Workspace, registered.Id, "golden-r1", Guid.NewGuid(), "Body");
        FindingCommentClaim claim = await store.Publications.ClaimAsync(command, RegistrationFingerprint.ForComment(command, locator), Token);
        // A deferred foreign key that a trigger violates makes the commit itself fail, after every statement succeeded.
        await store.ExecuteAsync($"""
            CREATE TABLE commit_probe (finding_id TEXT REFERENCES Findings(FindingId) DEFERRABLE INITIALLY DEFERRED);
            CREATE TRIGGER fail_commit AFTER UPDATE ON FindingCommentPublications
            BEGIN
                INSERT INTO commit_probe VALUES ('absent');
            END;
            """);

        ReviewStorageException error = await Assert.ThrowsAsync<ReviewStorageException>(() =>
            store.Publications.CompleteAsync(claim.Receipt with { Status = FindingCommentStatus.Rejected, Message = "Refused." }, Token));

        Assert.Equal(ReviewStorageFailure.OutcomeUnknown, error.Failure);
        Assert.Equal("Uncertain", await store.ScalarAsync<string>("SELECT Status AS Value FROM FindingCommentPublications"));
    }

    [Fact, Trait("Requirement", "review-read-side")]
    public async Task Reads_LoadRowsWithoutTrackingThem()
    {
        using var directory = new TemporaryDirectory();
        Store store = await Store.CreateAsync(directory);
        FindingResponse registered = await store.Findings.RegisterAsync(Golden(), Token);
        await store.Flags.RegisterAsync(Flag("read-flag"), Token);
        int trackedByWrites = store.TrackedEntities;

        await store.Query.ReadAsync(new ReviewQuery(CatalogSeed.Workspace), Token);
        FindingDetail? finding = await store.Query.FindFindingAsync(CatalogSeed.Workspace, registered.Id, Token);
        FlagDetail? flag = await store.Query.FindFlagAsync(CatalogSeed.Workspace, "read-flag", Token);
        RetainedFinding? retained = await store.FindingStorage.FindAsync(registered.Id, Token);
        await store.FindingStorage.QueryAsync(null, Token);
        FindingPublicationTarget? target = await store.Targets.FindTargetAsync(CatalogSeed.Workspace, new FindingId(registered.Id), Token);
        await store.Reviews.ListAsync(CatalogSeed.Workspace, Token);

        // The writes above did track rows, so the probe sees tracking when it happens.
        Assert.True(trackedByWrites > 0);
        Assert.Equal(trackedByWrites, store.TrackedEntities);
        Assert.NotNull(finding);
        Assert.NotNull(flag);
        Assert.NotNull(retained);
        Assert.NotNull(target);
    }

    [Fact, Trait("Requirement", "review-storage-failures")]
    public async Task BeginRegistrationAsync_LimitedHostWhoseCatalogCannotBeRead_ReportsTheStoreAsUnavailable()
    {
        using var directory = new TemporaryDirectory();
        Store store = await Store.CreateAsync(directory);
        var storage = new SqliteFindingStorageService(store.UnitOfWork, new UnreadableCatalog());

        ReviewStorageException error = await Assert.ThrowsAsync<ReviewStorageException>(() =>
            storage.BeginRegistrationAsync(new OperationKey("operation"), CatalogSeed.Repository, Token));

        Assert.Equal(ReviewStorageFailure.Unavailable, error.Failure);
        Assert.IsType<SqliteException>(error.InnerException);
    }

    [Fact, Trait("Requirement", "review-storage-failures")]
    public async Task BeginRegistrationAsync_RepositoryOutsideTheHostLimit_IsRefusedWithoutTheWriterLock()
    {
        using var directory = new TemporaryDirectory();
        Store store = await Store.CreateAsync(directory);
        var storage = new SqliteFindingStorageService(store.UnitOfWork, new LimitedEmptyCatalog());
        // Another writer holds the lock for the whole call. A refusal that asked for the lock would wait for it and fail.
        await using ReviewsDbContext holder = store.CreateContext();
        await holder.Database.OpenConnectionAsync(Token);
        await using SqliteTransaction held = ((SqliteConnection)holder.Database.GetDbConnection()).BeginTransaction(deferred: false);

        await Assert.ThrowsAsync<ReviewValidationException>(() =>
            storage.BeginRegistrationAsync(new OperationKey("operation"), CatalogSeed.Repository, Token));
    }

    [Fact, Trait("Requirement", "module-composition")]
    public void AddReviewsPersistence_ReturnsTheCollectionAndRejectsABlankPath()
    {
        var services = new ServiceCollection();

        Assert.Same(services, services.AddReviewsPersistence(Path.Combine(Path.GetTempPath(), "unused.db")));
        Assert.Throws<ArgumentException>(() => services.AddReviewsPersistence(" "));
    }

    private static RegisterFlag Flag(string id) => new(id, CatalogSeed.Workspace, CatalogSeed.Repository, "Flag title", "Flag description",
        "Raiser", new EvidencePayload(new("Flag reporter")), SeverityLevel.Low, "Flag report\nsecond line");

    private static RegisterFindingRequest Golden() => new("golden-operation", "Golden title", "Golden description", "golden-owner",
        "golden-repo", "golden-r1", 1, "High", Convert.ToBase64String(Encoding.UTF8.GetBytes("# Report\r\nLine\r\n")), GoldenRepository,
        new EvidencePayload(
            new("Reporter name", "RN", "subject-1"),
            [new(new("source-repo", "commit-1", "src/File.cs", "10-12"), "line one\r\nline two", "E1"), new(new("source-repo", "commit-1", "src/Other.cs"), "other")],
            "Assessment text",
            [new("Step one", "E1"), new("Step two")],
            new("Plan text", [new("Reproduced", "Runner", "Output é"), new("NotRun")],
                [new("obs-1", "golden-repo", "golden-r1", "source-repo", "commit-1", "Verified", new("source-repo", "commit-1", "src/File.cs", "10-12"),
                    new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.FromHours(1)), null, "Verifier", null, "Scope text")]),
            [new("https://example.test/doc", "Doc description", [new("Passage text", "Capturer")]), new("ref-2")]),
        "{\"k\":1}",
        new PullRequestPayload(new("github", "acme", "native-1"), 42, null, new("github", "fork-owner", "native-2"), "refs/heads/topic", "refs/heads/main",
            "PR title", "open", false, "author", new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero), null, new Uri("https://example.test/pr/42"),
            new DateTimeOffset(2026, 1, 2, 0, 0, 0, TimeSpan.Zero)));

    /// <summary>
    /// Composes every Reviews adapter and use case over one database file, the way production does.
    /// </summary>
    private sealed class Store
    {
        private readonly string _path;
        private readonly Factory _factory;

        private Store(string path)
        {
            _path = path;
            _factory = new Factory(path);
            UnitOfWork = new ReviewsUnitOfWork(_factory);
            var catalog = new SqliteWorkspaceCatalogQueryService(path);
            var clock = new Clock(Now);
            FindingStorage = new SqliteFindingStorageService(UnitOfWork, catalog);
            FlagStorage = new SqliteFlagStorageService(UnitOfWork);
            DecisionStorage = new SqliteFlagDecisionStorageService(UnitOfWork, catalog);
            Reviews = new SqlitePullRequestReviewStorageService(UnitOfWork, catalog);
            Targets = new SqliteFindingPublicationTargetReader(UnitOfWork, catalog);
            Publications = new SqliteFindingCommentPublicationStorage(UnitOfWork);
            Issues = new SqliteFindingIssuePublicationStorage(UnitOfWork);
            Query = new SqliteReviewQueryService(UnitOfWork, catalog);
            Findings = new FindingService(FindingStorage, catalog, clock);
            Flags = new FlagRegistrationService(FlagStorage, catalog, clock);
            Decisions = new FlagDecisionService(DecisionStorage, clock);
        }

        internal ReviewsUnitOfWork UnitOfWork { get; }
        internal int TrackedEntities => _factory.Tracked;
        internal SqliteFindingStorageService FindingStorage { get; }
        internal SqliteFlagStorageService FlagStorage { get; }
        internal SqliteFlagDecisionStorageService DecisionStorage { get; }
        internal SqlitePullRequestReviewStorageService Reviews { get; }
        internal SqliteFindingPublicationTargetReader Targets { get; }
        internal SqliteFindingCommentPublicationStorage Publications { get; }
        internal SqliteFindingIssuePublicationStorage Issues { get; }
        internal SqliteReviewQueryService Query { get; }
        internal FindingService Findings { get; }
        internal FlagRegistrationService Flags { get; }
        internal FlagDecisionService Decisions { get; }

        internal static async Task<Store> CreateAsync(TemporaryDirectory directory, bool migrate = true)
        {
            string path = Path.Combine(directory.Path, "reviews.db");
            if (migrate)
            {
                await EpicDatabaseMigrator.ApplyAsync(path, Token);
                await CatalogSeed.EnsureRepositoryAsync(path, cancellationToken: Token);
                await CatalogSeed.EnsureRepositoryAsync(path, GoldenRepository, Token);
            }
            else
            {
                // An empty SQLite file: it opens, and every table is missing.
                await using var connection = new SqliteConnection(EpicDatabase.ConnectionString(path));
                await connection.OpenAsync(Token);
            }

            return new Store(path);
        }

        internal ReviewsDbContext CreateContext() => ReviewsDbContext.Create(_path);

        internal async Task<T> ScalarAsync<T>(string sql)
        {
            await using ReviewsDbContext db = CreateContext();
            return await db.Database.SqlQueryRaw<T>(sql).SingleAsync(Token);
        }

        internal async Task ExecuteAsync(FormattableString sql)
        {
            await using ReviewsDbContext db = CreateContext();
            await db.Database.ExecuteSqlAsync(sql, Token);
        }
    }

    private sealed class Factory(string path) : IDbContextFactory<ReviewsDbContext>
    {
        private int _tracked;

        // Counts every row that a context of the adapters starts tracking.
        internal int Tracked => Volatile.Read(ref _tracked);

        public ReviewsDbContext CreateDbContext()
        {
            var context = ReviewsDbContext.Create(path);
            context.ChangeTracker.Tracked += (_, _) => Interlocked.Increment(ref _tracked);
            return context;
        }
    }

    /// <summary>
    /// Stands for the catalog of a host that is limited to one workspace and whose catalog tables cannot be read.
    /// </summary>
    private sealed class UnreadableCatalog : IWorkspaceCatalogQueryService
    {
        public WorkspaceAccess Access { get; } = WorkspaceAccess.Only(CatalogSeed.Workspace);

        public IReadOnlyList<WorkspaceSummary> ListWorkspaces(Guid? organizationId = null, CancellationToken cancellationToken = default) => throw Locked();

        public WorkspaceSummary? FindWorkspace(Guid workspaceId, CancellationToken cancellationToken = default) => throw Locked();

        public IReadOnlyList<RepositoryCheckout> ListRepositories(Guid workspaceId, Guid? organizationId = null, CancellationToken cancellationToken = default) => throw Locked();

        public RepositoryRegistration? FindRepository(Guid repositoryId, CancellationToken cancellationToken = default) => throw Locked();

        private static SqliteException Locked() => new("database is locked", 5);
    }

    /// <summary>
    /// Stands for the catalog of a host that is limited to one workspace without repositories, so every repository is outside its limit.
    /// </summary>
    private sealed class LimitedEmptyCatalog : IWorkspaceCatalogQueryService
    {
        public WorkspaceAccess Access { get; } = WorkspaceAccess.Only(CatalogSeed.Workspace);

        public IReadOnlyList<WorkspaceSummary> ListWorkspaces(Guid? organizationId = null, CancellationToken cancellationToken = default) => [];

        public WorkspaceSummary? FindWorkspace(Guid workspaceId, CancellationToken cancellationToken = default) => null;

        public IReadOnlyList<RepositoryCheckout> ListRepositories(Guid workspaceId, Guid? organizationId = null, CancellationToken cancellationToken = default) => [];

        public RepositoryRegistration? FindRepository(Guid repositoryId, CancellationToken cancellationToken = default) => null;
    }

    private sealed class Clock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
