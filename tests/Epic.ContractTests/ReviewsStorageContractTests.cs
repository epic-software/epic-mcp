using System.Text;
using System.Text.Json;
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
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using DomainFinding = Epic.Reviews.Domain.Finding;

namespace Epic.ContractTests;

/// <summary>
/// Pins what the Reviews store keeps on disk and how every adapter reports a store it cannot use.
/// </summary>
[Property("Boundary", "Contract")]
public sealed class ReviewsStorageContractTests : IDisposable
{
    private readonly TemporaryDirectory _directory = new();
    private Task<Store> Sut => Store.CreateAsync(_directory);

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

    public void Dispose() => _directory.Dispose();

    [Test, Property("Requirement", "review-read-side")]
    public async Task FindFindingAsync_UnavailableHostedMetadata_PreservesAssignedFindingEvidence()
    {
        Store store = await Sut;
        FindingResponse registered = await store.Findings.RegisterAsync(Golden(), Token);
        await using ReviewsDbContext context = store.CreateContext();
        var catalog = new SqliteWorkspaceCatalogQueryService(context.Database.GetDbConnection().DataSource);
        var query = new SqliteReviewQueryService(store.UnitOfWork, catalog, new UnreadableCatalog());

        FindingDetail? detail = await query.FindFindingAsync(CatalogSeed.Workspace, registered.Id, Token);

        await Assert.That(detail!.CurrentRevision.Id).IsEqualTo("golden-r1");
        await Assert.That(detail.HasLinkedGitHubRepository).IsFalse();
    }

    [Test, Property("Requirement", "review-stored-formats")]
    public async Task RegisterAsync_FullEvidence_StoresTheFrozenDocumentsAndColumns()
    {
        // Arrange
        Store store = await Sut;

        FindingResponse registered = await store.Findings.RegisterAsync(Golden(), Token);

        // Act
        var actual = await store.ScalarAsync<string>("SELECT ContentJson AS Value FROM ContentRevisions WHERE RevisionId = 'golden-r1'");

        // Assert
        await Assert.That(actual).IsEqualTo(GoldenContent);
        await Assert.That(await store.ScalarAsync<string>("SELECT ReferenceJson AS Value FROM ContentRevisions WHERE RevisionId = 'golden-r1'")).IsEqualTo(GoldenReference);
        await Assert.That(await store.ScalarAsync<string>("SELECT DigestSha256 AS Value FROM ContentRevisions WHERE RevisionId = 'golden-r1'")).IsEqualTo(GoldenDigest);
        await Assert.That(await store.ScalarAsync<string>("SELECT hex(ReportBytes) AS Value FROM ContentRevisions WHERE RevisionId = 'golden-r1'")).IsEqualTo("23205265706F72740D0A4C696E650D0A");
        await Assert.That(await store.ScalarAsync<string>(
            "SELECT RepositoryKey || '|' || Title || '|' || ShortDescription || '|' || Severity || '|' || EvidenceSchemaVersion || '|' || BlockMetadata AS Value FROM ContentRevisions WHERE RevisionId = 'golden-r1'")).IsEqualTo("golden-repo|Golden title|Golden description|High|1|{\"k\":1}");
        await Assert.That(await store.ScalarAsync<string>("SELECT SourceRepository AS Value FROM PullRequests")).IsEqualTo(GoldenSourceRepository);
        await Assert.That(await store.ScalarAsync<string>(
            "SELECT ProviderPrKey || '|' || Provider || '|' || ProviderOrganization || '|' || NativeRepositoryId || '|' || Number || '|' || WebUrl AS Value FROM PullRequests")).IsEqualTo("number:42|github|acme|native-1|42|https://example.test/pr/42");
        await Assert.That(await store.ScalarAsync<string>(
            "SELECT hex(RequestFingerprint) AS Value FROM FindingRegistrationReceipts WHERE OperationKey = 'golden-operation'")).IsEqualTo("FC7903AF79B0B34BD610A36CD53BE7AA4CBF20D974E419F4FEE235859F2B31C0");
        await Assert.That(await store.ScalarAsync<string>(
            "SELECT OwnerReference || '|' || SourceFlagId || '|' || InitialRevisionId || '|' || CurrentRevisionId || '|' || Version || '|' || CreatedUtc || '|' || UpdatedUtc AS Value FROM Findings")).IsEqualTo("golden-owner||golden-r1|golden-r1|0|639030027060000000|639030027060000000");
        await Assert.That(Now.EqualsExact(registered.RegisteredAt)).IsTrue();
    }

    [Test, Property("Requirement", "review-stored-formats")]
    public async Task GetAsync_RowWrittenByAnEarlierBuild_IsReadBackUnchanged()
    {
        // Arrange
        Store store = await Sut;
        FindingResponse registered = await store.Findings.RegisterAsync(Golden(), Token);
        // The literals are what earlier builds stored. Writing them back proves the reader accepts that exact text.
        await store.ExecuteAsync($"UPDATE ContentRevisions SET ContentJson = {GoldenContent}, ReferenceJson = {GoldenReference} WHERE RevisionId = 'golden-r1'");
        await store.ExecuteAsync($"UPDATE PullRequests SET SourceRepository = {GoldenSourceRepository}");

        // Act
        FindingDetailResponse detail = (await store.Findings.GetAsync(registered.Id, Token))!.Detail!;

        // Assert
        await Assert.That(detail.CurrentRevision.Digest).IsEqualTo(GoldenDigest);
        await Assert.That(detail.CurrentRevision.OptionalEvidence.Reporter).IsEqualTo(Golden().OptionalEvidence!.Reporter);
        await Assert.That(detail.CurrentRevision.OptionalEvidence.CodeExcerpts!.Select(excerpt => excerpt.Id)).IsEquivalentTo(new[] { "E1", null }, CollectionOrdering.Matching);
        await Assert.That(detail.CurrentRevision.OptionalEvidence.ReproductionReport!.ExecutionRuns!.Select(run => run.Outcome)).IsEquivalentTo(new[] { "Reproduced", "NotRun" }, CollectionOrdering.Matching);
        await Assert.That(detail.PullRequest!.SourceRepository).IsEqualTo(new PullRequestRepositoryPayload("github", "fork-owner", "native-2"));
        ReviewSnapshot snapshot = await store.Query.ReadAsync(new ReviewQuery(CatalogSeed.Workspace), Token);
        await Assert.That((snapshot.Findings.Items.Single()).Scope.PullRequest!.ObservedAtUtc).IsEqualTo(Golden().PullRequest!.ObservedAtUtc);
        await Assert.That((snapshot.Findings.Items.Single()).Revision.Reporter).IsEqualTo(new Epic.Reviews.Contracts.Reporter("Reporter name", "RN", "subject-1"));
        CodeLocationPayload reference = Golden().OptionalEvidence!.CodeExcerpts![0].Reference;
        await Assert.That(snapshot.Findings.Items.Single().Revision.Location).IsEqualTo(new RevisionLocation(reference.Path, reference.Lines));
    }

    [Test, Property("Requirement", "review-stored-formats")]
    public async Task Decision_AcceptedFlag_StoresTheFrozenReferenceAndProvenance()
    {
        // Arrange
        Store store = await Sut;
        await store.Flags.RegisterAsync(Flag("golden-flag"), Token);

        FlagDecisionReceipt receipt = await store.Decisions.DecideAsync(new DecideFlag(CatalogSeed.Workspace, "golden-flag", "flag-golden-flag", FlagVerdict.Accepted, "Decider"), Token);

        // Act
        var actual = await store.ScalarAsync<string>("SELECT AcceptedRevisionJson AS Value FROM FlagDecisions");

        // Assert
        await Assert.That(actual).IsEqualTo("""{"Scope":{"RepositoryKey":{"Value":"fixture-0001"}},"RevisionId":{"Value":"flag-golden-flag"}}""");
        await Assert.That(await store.ScalarAsync<string>(
            "SELECT Outcome || '|' || OperationKey || '|' || DecidedBy || '|' || ReviewedRevisionId || '|' || FindingInitialRevisionId || '|' || DecidedUtc AS Value FROM FlagDecisions")).IsEqualTo("Accepted|flag-decision:golden-flag|Decider|flag-golden-flag|flag-golden-flag|639030027060000000");
        await Assert.That(await store.ScalarAsync<string>(
            "SELECT State || '|' || RaisedBy || '|' || RaisedUtc || '|' || RevisionId || '|' || OwnerReference AS Value FROM Flags")).IsEqualTo("Accepted|Raiser|639030027060000000|flag-golden-flag|" + CatalogSeed.Workspace.ToString("D"));
        await Assert.That(await store.ScalarAsync<string>("SELECT hex(ReportBytes) AS Value FROM ContentRevisions WHERE RevisionId = 'flag-golden-flag'")).IsEqualTo("466C6167207265706F72740D0A7365636F6E64206C696E65");
        await Assert.That(await store.ScalarAsync<string>("SELECT FindingId AS Value FROM Findings WHERE SourceFlagId = 'golden-flag'")).IsEqualTo(receipt.FindingId);
    }

    /// <summary>
    /// A renamed repository preserves unresolved work. Reusing an old name or changing the PR cannot replay it.
    /// </summary>
    [Test, Property("Requirement", "review-stored-formats")]
    public async Task Replay_TransferredRepositoryKeepsBothFrozenIdentities()
    {
        var policy = new PublicationPolicy(new GitHubPublicationIdentity());
        ProviderRepositoryDto original = IssueRepository with { Organization = "https://github.com/acme" };
        ProviderRepositoryDto moved = original with { Organization = "https://github.com/other" };
        var issue = new OpenFindingIssue(CatalogSeed.Workspace, "finding", "golden-r1", new Guid("30000000-0000-0000-0000-0000000000dd"),
            "Title", "Body", RepositoryVisibility.Internal, original.NativeRepositoryId);
        byte[] issueHash = RegistrationFingerprint.ForIssue(issue, original);
        await Assert.That(Convert.ToHexString(issueHash)).IsEqualTo("102EB6A458A27F9173DA34DE03647A4D6CFAC7578C0D3D0BC7D5B8E4502B6134");
        var retained = new FindingIssueReceipt(issue.OperationKey, issue.FindingId, issue.RevisionId, issue.Title, issue.Body,
            issue.ConfirmedVisibility, FindingIssueStatus.Uncertain, null, null, null, new Uri("https://github.com/acme/repo"));
        await Assert.That(policy.ReplayIssue(issue, moved, retained, issueHash)).IsEqualTo(retained);
        await Assert.That(() => policy.ReplayIssue(issue, original with { NativeRepositoryId = "another" }, retained, issueHash))
            .ThrowsExactly<ReviewConflictException>();

        var comment = new PostFindingComment(CatalogSeed.Workspace, "finding", "golden-r1", new Guid("20000000-0000-0000-0000-0000000000cc"), "Body");
        var target = new PullRequestLocatorDto(original, "number:42");
        byte[] commentHash = RegistrationFingerprint.ForComment(comment, target);
        await Assert.That(Convert.ToHexString(commentHash)).IsEqualTo("EE6B8496DA16D530A8D4D627252C316A0141BEBE1E1933642B0A083FDE74E3E5");
        var pending = new FindingCommentReceipt(comment.OperationKey, comment.FindingId, comment.RevisionId, comment.Body, null,
            FindingCommentStatus.Uncertain, null, null, null);
        await Assert.That(policy.ReplayComment(comment, new(moved, target.Reference), pending, commentHash, target, null)).IsEqualTo(pending);
        await Assert.That(() => policy.ReplayComment(comment, new(moved, "number:43"), pending, commentHash, target, null))
            .ThrowsExactly<ReviewConflictException>();
    }

    [Test, Property("Requirement", "review-stored-formats")]
    public async Task CompleteAsync_PostedComment_StoresTheFrozenReceiptAndReadsItBack()
    {
        // Arrange
        Store store = await Sut;
        FindingResponse registered = await store.Findings.RegisterAsync(Golden(), Token);
        var locator = new PullRequestLocatorDto(new ProviderRepositoryDto("github", "acme", "native-1"), "number:42");
        var command = new PostFindingComment(CatalogSeed.Workspace, registered.Id, "golden-r1", new Guid("20000000-0000-0000-0000-0000000000cc"),
            "Body", new CommentAnchorDto("src/File.cs", 10, 11, "commit-1"));
        FindingCommentClaim claim = await store.Publications.ClaimAsync(command, locator, Token);
        FindingCommentReceipt posted = claim.Receipt with
        {
            Status = FindingCommentStatus.Posted,
            Comment = new CommentReferenceDto(locator, CommentKind.File, "c-1", "t-1"),
            Message = null,
            PostedAt = new DateTimeOffset(2026, 1, 3, 4, 5, 6, TimeSpan.Zero)
        };

        // Act
        await store.Publications.CompleteAsync(posted, Token);

        // Assert
        await Assert.That(claim.Dispatch).IsTrue();
        await Assert.That(await store.ScalarAsync<string>("SELECT ReceiptJson AS Value FROM FindingCommentPublications")).IsEqualTo(GoldenReceipt.Replace("FINDING", registered.Id, StringComparison.Ordinal));
        FindingCommentClaim replay = await store.Publications.ClaimAsync(command, locator, Token);
        await Assert.That(replay.Dispatch).IsFalse();
        await Assert.That(replay.Receipt).IsEqualTo(posted);
        FindingDetail detail = (await store.Query.FindFindingAsync(CatalogSeed.Workspace, registered.Id, Token))!;
        await Assert.That(detail.Comments.Single()).IsEqualTo(posted);
        await Assert.That(detail.Summary.HasPostedComment).IsTrue();
    }

    [Test, Property("Requirement", "review-storage-failures")]
    public async Task ClaimAsync_SameOperationKeyWithOtherContent_ReportsConflict()
    {
        // Arrange
        Store store = await Sut;
        FindingResponse registered = await store.Findings.RegisterAsync(Golden(), Token);
        var locator = new PullRequestLocatorDto(new ProviderRepositoryDto("github", "acme", "native-1"), "number:42");
        var command = new PostFindingComment(CatalogSeed.Workspace, registered.Id, "golden-r1", Guid.NewGuid(), "Body");
        await store.Publications.ClaimAsync(command, locator, Token);
        PostFindingComment other = command with { Body = "Other body" };

        // Act
        Func<Task> act = () =>
            store.Publications.ClaimAsync(other, locator, Token);

        // Assert
        ReviewConflictException error = (await Assert.That(act).ThrowsExactly<ReviewConflictException>())!;

        await Assert.That(error.Message).Contains("different content or placement", StringComparison.Ordinal);
    }

    [Test, Property("Requirement", "review-stored-formats")]
    public async Task CompleteAsync_OpenedIssue_StoresTheFrozenReceiptAndReadsItBack()
    {
        // Arrange
        Store store = await Sut;
        FindingResponse registered = await store.Findings.RegisterAsync(Golden(), Token);
        var command = new OpenFindingIssue(CatalogSeed.Workspace, registered.Id, "golden-r1", new Guid("30000000-0000-0000-0000-0000000000dd"),
            "Title", "Body", RepositoryVisibility.Internal, IssueRepository.NativeRepositoryId);
        FindingIssueClaim claim = await store.Issues.ClaimAsync(command, IssueRepository, Token);
        FindingIssueReceipt opened = claim.Receipt with
        {
            Status = FindingIssueStatus.Opened,
            Issue = new IssueReferenceDto(IssueRepository, 55, "6430608264", new Uri("https://github.com/acme/repo/issues/55")),
            Message = null,
            OpenedAt = new DateTimeOffset(2026, 1, 3, 4, 5, 6, TimeSpan.Zero)
        };

        // Act
        await store.Issues.CompleteAsync(opened, Token);

        // Assert
        await Assert.That(claim.Dispatch).IsTrue();
        await Assert.That(claim.Receipt.Status).IsEqualTo(FindingIssueStatus.Uncertain);
        await Assert.That(await store.ScalarAsync<string>("SELECT ReceiptJson AS Value FROM FindingIssuePublications")).IsEqualTo(GoldenIssueReceipt.Replace("FINDING", registered.Id, StringComparison.Ordinal));
        await Assert.That(await store.ScalarAsync<string>("SELECT Status AS Value FROM FindingIssuePublications")).IsEqualTo("Opened");
        FindingIssueClaim replay = await store.Issues.ClaimAsync(command, IssueRepository, Token);
        await Assert.That(replay.Dispatch).IsFalse();
        await Assert.That(replay.Receipt).IsEqualTo(opened);
        FindingDetail detail = (await store.Query.FindFindingAsync(CatalogSeed.Workspace, registered.Id, Token))!;
        await Assert.That(detail.Issues.Single()).IsEqualTo(opened);
    }

    [Test, Property("Requirement", "review-storage-failures")]
    public async Task ClaimAsync_IssueKeyWithOtherContent_ReportsConflict()
    {
        // Arrange
        Store store = await Sut;
        FindingResponse registered = await store.Findings.RegisterAsync(Golden(), Token);
        var command = new OpenFindingIssue(CatalogSeed.Workspace, registered.Id, "golden-r1", Guid.NewGuid(), "Title", "Body", RepositoryVisibility.Private, IssueRepository.NativeRepositoryId);
        await store.Issues.ClaimAsync(command, IssueRepository, Token);
        OpenFindingIssue other = command with { ConfirmedVisibility = RepositoryVisibility.Public };

        // Act
        Func<Task> act = () =>
            store.Issues.ClaimAsync(other, IssueRepository, Token);

        // Assert
        ReviewConflictException error = (await Assert.That(act).ThrowsExactly<ReviewConflictException>())!;

        await Assert.That(error.Message).Contains("different issue", StringComparison.Ordinal);
    }

    [Test, Property("Requirement", "finding-issue-publication")]
    public async Task ClaimAsync_RejectedIssue_MayBeClaimedAgainAndAnUncertainOneMayNot()
    {
        // Arrange
        Store store = await Sut;
        FindingResponse registered = await store.Findings.RegisterAsync(Golden(), Token);
        var command = new OpenFindingIssue(CatalogSeed.Workspace, registered.Id, "golden-r1", Guid.NewGuid(), "Title", "Body", RepositoryVisibility.Private, IssueRepository.NativeRepositoryId);
        FindingIssueClaim first = await store.Issues.ClaimAsync(command, IssueRepository, Token);

        FindingIssueClaim whileUncertain = await store.Issues.ClaimAsync(command, IssueRepository, Token);
        await store.Issues.CompleteAsync(first.Receipt with { Status = FindingIssueStatus.Rejected, Message = "Refused." }, Token);

        // Act
        FindingIssueClaim afterRejection = await store.Issues.ClaimAsync(command, IssueRepository, Token);

        // Assert
        await Assert.That(whileUncertain.Dispatch).IsFalse();
        await Assert.That(whileUncertain.Receipt.Status).IsEqualTo(FindingIssueStatus.Uncertain);
        await Assert.That(afterRejection.Dispatch).IsTrue();
    }

    [Test, Property("Requirement", "finding-issue-publication")]
    public async Task ClaimAsync_FindingWithAnOpenedIssue_AdmitsNoOtherKeyAndTheStoreKeepsOneOpenedIssue()
    {
        // Arrange
        Store store = await Sut;
        FindingResponse registered = await store.Findings.RegisterAsync(Golden(), Token);
        var first = new OpenFindingIssue(CatalogSeed.Workspace, registered.Id, "golden-r1", Guid.NewGuid(), "Title", "Body", RepositoryVisibility.Private, IssueRepository.NativeRepositoryId);
        OpenFindingIssue second = first with { OperationKey = Guid.NewGuid() };
        var reference = new IssueReferenceDto(IssueRepository, 55, "6430608264", new Uri("https://github.com/acme/repo/issues/55"));
        FindingIssueClaim firstClaim = await store.Issues.ClaimAsync(first, IssueRepository, Token);

        // Act
        Func<Task> act = () =>
            store.Issues.ClaimAsync(second, IssueRepository, Token);

        // Assert
        await Assert.That(act).ThrowsExactly<ReviewConflictException>();
        await store.Issues.CompleteAsync(firstClaim.Receipt with { Status = FindingIssueStatus.Opened, Issue = reference, Message = null, OpenedAt = Now }, Token);

        OpenFindingIssue third = first with { OperationKey = Guid.NewGuid() };
        ReviewConflictException refused = (await Assert.That(() =>
            store.Issues.ClaimAsync(third, IssueRepository, Token)).ThrowsExactly<ReviewConflictException>())!;

        await Assert.That(refused.Message).Contains("already has an issue", StringComparison.Ordinal);
        await Assert.That(await store.ScalarAsync<long>("SELECT COUNT(*) AS Value FROM FindingIssuePublications WHERE Status = 'Opened'")).IsEqualTo(1L);
    }

    [Test, Property("Requirement", "finding-comment-publication")]
    public async Task FindTargetAsync_ReadsRevisionsAndPullRequestOnlyWithinTheWorkspace()
    {
        // Arrange
        Store store = await Sut;
        FindingResponse registered = await store.Findings.RegisterAsync(Golden(), Token);
        FindingResponse withoutPullRequest = await store.Findings.RegisterAsync(Golden() with { OperationKey = "other", RevisionId = "golden-r2", PullRequest = null }, Token);

        // Act
        FindingPublicationTarget target = (await store.Targets.FindTargetAsync(CatalogSeed.Workspace, new FindingId(registered.Id), Token))!;

        // Assert
        await Assert.That(target.RepositoryId).IsEqualTo(GoldenRepository);
        await Assert.That(target.CurrentRevision.Digest).IsEqualTo(GoldenDigest);
        await Assert.That(target.CurrentRevision).IsSameReferenceAs(target.InitialRevision);
        await Assert.That(target.PullRequest).IsEqualTo(new PullRequestIdentity(new PullRequestRepository("github", "acme", "native-1"), "number:42"));
        await Assert.That((await store.Targets.FindTargetAsync(CatalogSeed.Workspace, new FindingId(withoutPullRequest.Id), Token))!.PullRequest).IsNull();
        await Assert.That(await store.Targets.FindTargetAsync(Guid.NewGuid(), new FindingId(registered.Id), Token)).IsNull();
        await Assert.That(await store.Targets.FindTargetAsync(CatalogSeed.Workspace, new FindingId("absent"), Token)).IsNull();
    }

    [Test, Property("Requirement", "review-storage-failures")]
    public async Task GetAsync_StoredNoteOutsideTheLifetimeOfItsFinding_IsAStorageFailureNotInvalidInput()
    {
        // Arrange
        Store store = await Sut;
        FindingResponse registered = await store.Findings.RegisterAsync(Golden(), Token);
        await store.ExecuteAsync($"""
            INSERT INTO FindingNotes (FindingId, NoteId, Ordinal, Body, CreatedAt, UpdatedAt, PlacementJson)
            VALUES ({registered.Id}, 'note-1', 0, 'Written before the Finding existed.', '2020-01-01 00:00:00+00:00', '2020-01-01 00:00:00+00:00', NULL)
            """);

        // Act
        Func<Task> act = () => store.Findings.GetAsync(registered.Id, Token).AsTask();

        // Assert
        ReviewStorageException error = (await Assert.That(act).ThrowsExactly<ReviewStorageException>())!;

        await Assert.That(error.Failure).IsEqualTo(ReviewStorageFailure.Unavailable);
        await Assert.That(error.InnerException).IsTypeOf<InvalidDataException>();
        await Assert.That(error.InnerException!.InnerException).IsTypeOf<ReviewRuleException>();
    }

    [Test, Property("Requirement", "review-storage-failures")]
    public async Task EveryAdapter_StoreWithoutSchema_ReportsTheStoreAsUnavailable()
    {
        // Arrange
        Store store = await Store.CreateAsync(_directory, migrate: false);
        var locator = new PullRequestLocatorDto(new ProviderRepositoryDto("github", "acme", "native-1"), "number:42");
        var command = new PostFindingComment(CatalogSeed.Workspace, "finding", "revision", Guid.NewGuid(), "Body");
        var receipt = new FindingCommentReceipt(command.OperationKey, "finding", "revision", "Body", null, FindingCommentStatus.Rejected, null, "Refused.", null);
        var issue = new OpenFindingIssue(CatalogSeed.Workspace, "finding", "revision", Guid.NewGuid(), "Title", "Body", RepositoryVisibility.Private, IssueRepository.NativeRepositoryId);
        var issueReceipt = new FindingIssueReceipt(issue.OperationKey, "finding", "revision", "Title", "Body", RepositoryVisibility.Private,
            FindingIssueStatus.Rejected, null, "Refused.", null);

        // Act
        var operations = new Dictionary<string, Func<Task>>
        {
            ["issue claim"] = () => store.Issues.ClaimAsync(issue, IssueRepository, Token),
            ["issue completion"] = () => store.Issues.CompleteAsync(issueReceipt, Token),
            ["review list"] = () => store.Reviews.ListAsync(CatalogSeed.Workspace, Token),
            ["review membership"] = () => store.Reviews.IsRetainedAsync(CatalogSeed.Workspace, CatalogSeed.Repository, locator, Token),
            ["comment target"] = () => store.Targets.FindTargetAsync(CatalogSeed.Workspace, new FindingId("finding"), Token),
            ["comment claim"] = () => store.Publications.ClaimAsync(command, locator, Token),
            ["comment completion"] = () => store.Publications.CompleteAsync(receipt, Token),
            ["finding read"] = () => store.FindingStorage.FindAsync("finding", Token),
            ["finding query"] = () => store.FindingStorage.QueryAsync(null, Token),
            ["finding registration"] = () => store.FindingStorage.BeginRegistrationAsync(new OperationKey("operation"), CatalogSeed.Repository, Token),
            ["flag write"] = () => store.FlagStorage.BeginAsync(new FlagId("flag"), Token),
            ["flag decision"] = () => store.DecisionStorage.LoadAsync(CatalogSeed.Workspace, new FlagId("flag"), Token),
            ["inventory"] = () => store.Query.ReadAsync(new ReviewQuery(CatalogSeed.Workspace), Token),
            ["finding detail"] = () => store.Query.FindFindingAsync(CatalogSeed.Workspace, "finding", Token),
            ["flag detail"] = () => store.Query.FindFlagAsync(CatalogSeed.Workspace, "flag", Token)
        };

        // Assert
        foreach (Func<Task> operation in operations.Values)
        {
            ReviewStorageException failure = (await Assert.That(operation).Throws<ReviewStorageException>())!;
            await Assert.That(failure.Failure).IsEqualTo(ReviewStorageFailure.Unavailable);
            Exception? cause = failure.InnerException is WorkspaceStorageException { OutcomeUnknown: false } catalogFailure
                ? catalogFailure.InnerException
                : failure.InnerException;
            await Assert.That(cause).IsTypeOf<SqliteException>();
        }
    }

    [Test, Property("Requirement", "review-storage-failures")]
    public async Task CompleteAsync_ClaimThatDoesNotExist_ReportsTheStoreAsInvalid()
    {
        // Arrange
        Store store = await Sut;
        var receipt = new FindingCommentReceipt(Guid.NewGuid(), "finding", "revision", "Body", null, FindingCommentStatus.Rejected, null, "Refused.", null);

        // Act
        Func<Task> act = () => store.Publications.CompleteAsync(receipt, Token);

        // Assert
        ReviewStorageException error = (await Assert.That(act).ThrowsExactly<ReviewStorageException>())!;

        await Assert.That(error.Failure).IsEqualTo(ReviewStorageFailure.Unavailable);
        await Assert.That(error.InnerException).IsTypeOf<InvalidDataException>();
    }

    [Test, Property("Requirement", "finding-query-unicode")]
    [Arguments("Éclair", "éCLAIR", 1L)]
    [Arguments("Éclair", "eclair", 0L)]
    [Arguments("100%_done", "%_", 1L)]
    public async Task SearchFunction_IsAvailableOnEveryConnectionAReviewsContextOpens(string value, string term, long expected)
    {
        // Arrange
        Store store = await Sut;
        // No query of the adapters has run on these connections; the function must exist anyway.
        await using ReviewsDbContext first = store.CreateContext();
        await using ReviewsDbContext second = store.CreateContext();

        // Act
        var actual = await first.Database.SqlQuery<long>($"SELECT epic_contains({value}, {term}) AS Value").SingleAsync(Token);

        // Assert
        await Assert.That(actual).IsEqualTo(expected);
        await Assert.That(await second.Database.SqlQuery<long>($"SELECT epic_contains({value}, {term}) AS Value").SingleAsync(Token)).IsEqualTo(expected);
    }

    [Test, Property("Requirement", "labs-workspace-pull-requests")]
    public async Task IsRetainedAsync_AnswersForOneReviewWithoutListingTheWorkspace()
    {
        // Arrange
        Store store = await Sut;
        var target = new PullRequestRepository("github", "acme", "native-1");
        var pullRequest = new PullRequest(target, 42, null, null, null, null, "Change", "open", false, null, null, null, null, Now);
        var locator = new PullRequestLocatorDto(new ProviderRepositoryDto("github", "acme", "native-1"), "number:42");

        // Act
        var actual = await store.Reviews.IsRetainedAsync(CatalogSeed.Workspace, CatalogSeed.Repository, locator, Token);

        // Assert
        await Assert.That(actual).IsFalse();

        await store.Reviews.SelectForReviewAsync(CatalogSeed.Workspace, CatalogSeed.Repository, pullRequest, Token);

        await Assert.That(await store.Reviews.IsRetainedAsync(CatalogSeed.Workspace, CatalogSeed.Repository, locator, Token)).IsTrue();
        await Assert.That(await store.Reviews.IsRetainedAsync(CatalogSeed.Workspace, CatalogSeed.Repository, locator with { Reference = "number:43" }, Token)).IsFalse();
        await Assert.That(await store.Reviews.IsRetainedAsync(CatalogSeed.Workspace, Guid.NewGuid(), locator, Token)).IsFalse();
        await Assert.That(await store.Reviews.IsRetainedAsync(Guid.NewGuid(), CatalogSeed.Repository, locator, Token)).IsFalse();
        await Assert.That((await store.Reviews.ListAsync(CatalogSeed.Workspace, Token)).Single()).IsEqualTo(new PullRequestReviewReference(CatalogSeed.Repository, locator));
    }

    [Test, Property("Requirement", "review-stored-formats")]
    public async Task FlagStates_AreStoredUnderTheirFrozenNames()
    {
        // Arrange
        Store store = await Sut;
        await store.Flags.RegisterAsync(Flag("raised-flag"), Token);
        await store.Flags.RegisterAsync(Flag("dismissed-flag"), Token);

        await store.Decisions.DecideAsync(new DecideFlag(CatalogSeed.Workspace, "dismissed-flag", "flag-dismissed-flag", FlagVerdict.Dismissed, "Decider"), Token);

        // Act
        var actual = await store.ScalarAsync<string>("SELECT State AS Value FROM Flags WHERE FlagId = 'raised-flag'");

        // Assert
        await Assert.That(actual).IsEqualTo("Raised");
        await Assert.That(await store.ScalarAsync<string>("SELECT State AS Value FROM Flags WHERE FlagId = 'dismissed-flag'")).IsEqualTo("Dismissed");
        await Assert.That(await store.ScalarAsync<string>("SELECT Outcome AS Value FROM FlagDecisions WHERE FlagId = 'dismissed-flag'")).IsEqualTo("Dismissed");
        ReviewSnapshot snapshot = await store.Query.ReadAsync(new ReviewQuery(CatalogSeed.Workspace), Token);
        await Assert.That(snapshot.Flags.Items.Select(flag => flag.Status)).IsEquivalentTo([FlagStatus.Dismissed, FlagStatus.Raised], CollectionOrdering.Matching);
    }

    [Test, Property("Requirement", "review-storage-failures")]
    public async Task FindFlagAsync_StoredStateOutsideTheFrozenNames_IsAStorageFailure()
    {
        // Arrange
        Store store = await Sut;
        await store.Flags.RegisterAsync(Flag("cased-flag"), Token);
        await store.ExecuteAsync($"UPDATE Flags SET State = 'raised'");

        // Act
        Func<Task<FlagDetail?>> act = () => store.Query.FindFlagAsync(CatalogSeed.Workspace, "cased-flag", Token);

        // Assert
        ReviewStorageException error = (await Assert.That(act).ThrowsExactly<ReviewStorageException>())!;

        await Assert.That(error.Failure).IsEqualTo(ReviewStorageFailure.Unavailable);
        await Assert.That(error.InnerException).IsTypeOf<InvalidDataException>();
    }

    /// <summary>
    /// Keeps readable history when receipts or the comment store fail, and retains posted status when readable.
    /// </summary>
    [Test, Property("Requirement", "review-storage-failures")]
    [Arguments(true, false)]
    [Arguments(false, false)]
    [Arguments(true, true)]
    public async Task FindFindingAsync_UnreadableHistory_PreservesEvidenceAndOtherReceipts(bool corruptComments, bool missingCommentStore)
    {
        Store store = await Sut;
        FindingResponse registered = await store.Findings.RegisterAsync(Golden(), Token);
        var locator = new PullRequestLocatorDto(new ProviderRepositoryDto("github", "acme", "native-1"), "number:42");
        var command = new PostFindingComment(CatalogSeed.Workspace, registered.Id, "golden-r1", Guid.NewGuid(), "Body");
        FindingCommentClaim comment = await store.Publications.ClaimAsync(command, locator, Token);
        FindingCommentReceipt posted = await store.Publications.CompleteAsync(comment.Receipt with
        {
            Status = FindingCommentStatus.Posted,
            Comment = new CommentReferenceDto(locator, CommentKind.General, "c-1", "t-1"),
            Message = null,
            PostedAt = Now
        }, Token);

        var issueCommand = new OpenFindingIssue(CatalogSeed.Workspace, registered.Id, "golden-r1", Guid.NewGuid(),
            "Title", "Body", RepositoryVisibility.Internal, IssueRepository.NativeRepositoryId);
        FindingIssueClaim issue = await store.Issues.ClaimAsync(issueCommand, IssueRepository, Token);
        FindingIssueReceipt opened = await store.Issues.CompleteAsync(issue.Receipt with
        {
            Status = FindingIssueStatus.Opened,
            Issue = new IssueReferenceDto(IssueRepository, 55, "6430608264", new Uri("https://github.com/acme/repo/issues/55")),
            Message = null,
            OpenedAt = Now
        }, Token);

        const string malformed = "{";
        if (missingCommentStore)
        {
            await store.ExecuteAsync($"ALTER TABLE FindingCommentPublications RENAME TO UnreadableCommentPublications");
        }
        else if (corruptComments)
        {
            await store.ExecuteAsync($"UPDATE FindingCommentPublications SET ReceiptJson = {malformed}");
        }
        else
        {
            await store.ExecuteAsync($"UPDATE FindingIssuePublications SET ReceiptJson = {malformed}");
        }

        FindingDetail actual = (await store.Query.FindFindingAsync(CatalogSeed.Workspace, registered.Id, Token))!;
        JsonElement payload = JsonSerializer.SerializeToElement(actual);
        FindingDetail decoded = payload.Deserialize<FindingDetail>()!;

        await Assert.That(actual.CurrentRevision.Id).IsEqualTo("golden-r1");
        await Assert.That(actual.Summary.HasPostedComment).IsEqualTo(!missingCommentStore);
        await Assert.That(decoded.Summary.HasPostedComment).IsEqualTo(!missingCommentStore);
        if (corruptComments)
        {
            await Assert.That(payload.TryGetProperty(nameof(FindingDetail.Comments), out _)).IsFalse();
            await Assert.That(decoded.Comments.IsDefault).IsTrue();
            await Assert.That(decoded.Issues.Single()).IsEqualTo(opened);
        }
        else
        {
            await Assert.That(payload.TryGetProperty(nameof(FindingDetail.Issues), out _)).IsFalse();
            await Assert.That(decoded.Issues.IsDefault).IsTrue();
            await Assert.That(decoded.Comments.Single()).IsEqualTo(posted);
        }
    }

    /// <summary>
    /// Distinguishes a readable empty publication history from an omitted one after decoding.
    /// </summary>
    [Test, Property("Requirement", "review-storage-failures")]
    public async Task FindingDetail_RoundTrip_PreservesEmptyAndOmittedHistory()
    {
        Store store = await Sut;
        FindingResponse registered = await store.Findings.RegisterAsync(Golden(), Token);
        FindingDetail actual = (await store.Query.FindFindingAsync(CatalogSeed.Workspace, registered.Id, Token))!;

        FindingDetail withoutComments = JsonSerializer.SerializeToElement(actual with { Comments = default }).Deserialize<FindingDetail>()!;
        await Assert.That(withoutComments.Comments.IsDefault).IsTrue();
        await Assert.That(!withoutComments.Issues.IsDefault && withoutComments.Issues.IsEmpty).IsTrue();

        FindingDetail withoutIssues = JsonSerializer.SerializeToElement(actual with { Issues = default }).Deserialize<FindingDetail>()!;
        await Assert.That(!withoutIssues.Comments.IsDefault && withoutIssues.Comments.IsEmpty).IsTrue();
        await Assert.That(withoutIssues.Issues.IsDefault).IsTrue();
    }

    /// <summary>
    /// Keeps registration replay tied to the original evidence after a Flag is revised.
    /// </summary>
    [Test, Property("Requirement", "review-storage-failures")]
    public async Task RegisterAsync_MissingOriginalFlagRevision_ReportsUnavailable()
    {
        Store store = await Sut;
        RegisterFlag original = Flag("revised-flag");
        await store.Flags.RegisterAsync(original, Token);
        await store.Flags.ReviseAsync(new ReviseFlag("revised-flag", CatalogSeed.Workspace, "new-revision",
            "Revised title", "Revised body", new EvidencePayload(new("Reviser")), SeverityLevel.Low, "Revised report"), Token);
        await store.ExecuteAsync($"DELETE FROM ContentRevisions WHERE RevisionId = 'flag-revised-flag'");

        ReviewStorageException failure = (await Assert.That(() => store.Flags.RegisterAsync(original, Token))
            .ThrowsExactly<ReviewStorageException>())!;
        await Assert.That(failure.Failure).IsEqualTo(ReviewStorageFailure.Unavailable);
    }

    [Test, Property("Requirement", "review-stored-formats")]
    public async Task Publication_StoresItsStatusUnderTheFrozenNamesInTheColumnAndInTheReceipt()
    {
        // Arrange
        const string StoredStatus = "SELECT Status || '|' || json_extract(ReceiptJson, '$.status') AS Value FROM FindingCommentPublications";
        Store store = await Sut;
        FindingResponse registered = await store.Findings.RegisterAsync(Golden(), Token);
        var locator = new PullRequestLocatorDto(new ProviderRepositoryDto("github", "acme", "native-1"), "number:42");
        var command = new PostFindingComment(CatalogSeed.Workspace, registered.Id, "golden-r1", Guid.NewGuid(), "Body");

        FindingCommentClaim claim = await store.Publications.ClaimAsync(command, locator, Token);

        // Act
        var actual = await store.ScalarAsync<string>(StoredStatus);

        // Assert
        await Assert.That(actual).IsEqualTo("Uncertain|Uncertain");

        await store.Publications.CompleteAsync(claim.Receipt with { Status = FindingCommentStatus.Rejected, Message = "Refused." }, Token);
        await Assert.That(await store.ScalarAsync<string>(StoredStatus)).IsEqualTo("Rejected|Rejected");

        FindingCommentClaim retry = await store.Publications.ClaimAsync(command, locator, Token);
        await store.Publications.CompleteAsync(retry.Receipt with
        {
            Status = FindingCommentStatus.Posted,
            Comment = new CommentReferenceDto(locator, CommentKind.General, "c-1", "t-1"),
            Message = null,
            PostedAt = Now
        }, Token);
        await Assert.That(await store.ScalarAsync<string>(StoredStatus)).IsEqualTo("Posted|Posted");
    }

    [Test, Property("Requirement", "finding-comment-publication")]
    public async Task CompleteAsync_ReceiptThatIsAlreadyPosted_IsNotReplacedByALaterCompletion()
    {
        // Arrange
        Store store = await Sut;
        FindingResponse registered = await store.Findings.RegisterAsync(Golden(), Token);
        var locator = new PullRequestLocatorDto(new ProviderRepositoryDto("github", "acme", "native-1"), "number:42");
        var command = new PostFindingComment(CatalogSeed.Workspace, registered.Id, "golden-r1", Guid.NewGuid(), "Body");
        FindingCommentClaim claim = await store.Publications.ClaimAsync(command, locator, Token);
        FindingCommentReceipt posted = claim.Receipt with
        {
            Status = FindingCommentStatus.Posted,
            Comment = new CommentReferenceDto(locator, CommentKind.General, "c-1", "t-1"),
            Message = null,
            PostedAt = Now
        };
        await store.Publications.CompleteAsync(posted, Token);

        // Act
        FindingCommentReceipt retained = await store.Publications.CompleteAsync(
            claim.Receipt with { Status = FindingCommentStatus.Rejected, Message = "Late refusal." }, Token);

        // Assert
        await Assert.That(retained).IsEqualTo(posted);
        await Assert.That(await store.ScalarAsync<string>("SELECT Status AS Value FROM FindingCommentPublications")).IsEqualTo("Posted");
    }

    [Test, Property("Requirement", "finding-comment-publication")]
    public async Task ClaimAsync_CommitThatFails_ReportsTheOutcomeAsUnknownAndStoresNoClaim()
    {
        // Arrange
        Store store = await Sut;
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

        // Act
        Func<Task> act = () =>
            store.Publications.ClaimAsync(command, locator, Token);

        // Assert
        ReviewStorageException error = (await Assert.That(act).ThrowsExactly<ReviewStorageException>())!;

        await Assert.That(error.Failure).IsEqualTo(ReviewStorageFailure.OutcomeUnknown);
        await Assert.That(await store.ScalarAsync<int>("SELECT count(*) AS Value FROM FindingCommentPublications")).IsEqualTo(0);
    }

    [Test, Property("Requirement", "finding-comment-publication")]
    public async Task CompleteAsync_CommitThatFails_ReportsTheOutcomeAsUnknownAndKeepsTheClaim()
    {
        // Arrange
        Store store = await Sut;
        FindingResponse registered = await store.Findings.RegisterAsync(Golden(), Token);
        var locator = new PullRequestLocatorDto(new ProviderRepositoryDto("github", "acme", "native-1"), "number:42");
        var command = new PostFindingComment(CatalogSeed.Workspace, registered.Id, "golden-r1", Guid.NewGuid(), "Body");
        FindingCommentClaim claim = await store.Publications.ClaimAsync(command, locator, Token);
        // A deferred foreign key that a trigger violates makes the commit itself fail, after every statement succeeded.
        await store.ExecuteAsync($"""
            CREATE TABLE commit_probe (finding_id TEXT REFERENCES Findings(FindingId) DEFERRABLE INITIALLY DEFERRED);
            CREATE TRIGGER fail_commit AFTER UPDATE ON FindingCommentPublications
            BEGIN
                INSERT INTO commit_probe VALUES ('absent');
            END;
            """);

        // Act
        Func<Task> act = () =>
            store.Publications.CompleteAsync(claim.Receipt with { Status = FindingCommentStatus.Rejected, Message = "Refused." }, Token);

        // Assert
        ReviewStorageException error = (await Assert.That(act).ThrowsExactly<ReviewStorageException>())!;

        await Assert.That(error.Failure).IsEqualTo(ReviewStorageFailure.OutcomeUnknown);
        await Assert.That(await store.ScalarAsync<string>("SELECT Status AS Value FROM FindingCommentPublications")).IsEqualTo("Uncertain");
    }

    [Test, Property("Requirement", "review-read-side")]
    public async Task Reads_LoadRowsWithoutTrackingThem()
    {
        // Arrange
        Store store = await Sut;
        FindingResponse registered = await store.Findings.RegisterAsync(Golden(), Token);
        await store.Flags.RegisterAsync(Flag("read-flag"), Token);
        int trackedByWrites = store.TrackedEntities;

        await store.Query.ReadAsync(new ReviewQuery(CatalogSeed.Workspace), Token);
        FindingDetail? finding = await store.Query.FindFindingAsync(CatalogSeed.Workspace, registered.Id, Token);
        FlagDetail? flag = await store.Query.FindFlagAsync(CatalogSeed.Workspace, "read-flag", Token);
        RetainedFinding? retained = await store.FindingStorage.FindAsync(registered.Id, Token);
        await store.FindingStorage.QueryAsync(null, Token);
        FindingPublicationTarget? target = await store.Targets.FindTargetAsync(CatalogSeed.Workspace, new FindingId(registered.Id), Token);

        // Act
        await store.Reviews.ListAsync(CatalogSeed.Workspace, Token);

        // Assert
        // The writes above did track rows, so the probe sees tracking when it happens.
        await Assert.That(trackedByWrites > 0).IsTrue();
        await Assert.That(store.TrackedEntities).IsEqualTo(trackedByWrites);
        await Assert.That(finding).IsNotNull();
        await Assert.That(flag).IsNotNull();
        await Assert.That(retained).IsNotNull();
        await Assert.That(target).IsNotNull();
    }

    [Test, Property("Requirement", "review-read-side")]
    [Arguments(false)]
    [Arguments(true)]
    public async Task FindFindingAsync_CancelledAfterTheFirstReceipt_StopsMaterializingHistory(bool issues)
    {
        using var request = new CancellationTokenSource();
        var interceptor = new CancelAfterReceipt(issues ? "FindingIssuePublicationRow" : "FindingCommentPublicationRow", request);
        Store store = await Store.CreateAsync(_directory, interceptor: interceptor);
        FindingResponse finding = await store.Findings.RegisterAsync(Golden(), Token);
        var locator = new PullRequestLocatorDto(IssueRepository, "number:42");
        for (int attempt = 0; attempt < 2; attempt++)
        {
            if (issues)
            {
                var command = new OpenFindingIssue(CatalogSeed.Workspace, finding.Id, "golden-r1", Guid.NewGuid(),
                    "Title", "Body", RepositoryVisibility.Internal, IssueRepository.NativeRepositoryId);
                FindingIssueClaim claim = await store.Issues.ClaimAsync(command, IssueRepository, Token);
                await store.Issues.CompleteAsync(claim.Receipt with { Status = FindingIssueStatus.Rejected, Message = "Refused." }, Token);
            }
            else
            {
                var command = new PostFindingComment(CatalogSeed.Workspace, finding.Id, "golden-r1", Guid.NewGuid(), "Body");
                await store.Publications.ClaimAsync(command, locator, Token);
            }
        }
        interceptor.Armed = true;

        Task<FindingDetail?> read = store.Query.FindFindingAsync(CatalogSeed.Workspace, finding.Id, request.Token);

        await Assert.That(() => read).Throws<OperationCanceledException>();
        await Assert.That(interceptor.Materialized).IsEqualTo(1);
    }

    private sealed class CancelAfterReceipt(string entityName, CancellationTokenSource request) : IMaterializationInterceptor
    {
        internal bool Armed { get; set; }
        internal int Materialized { get; private set; }

        public object InitializedInstance(MaterializationInterceptionData data, object entity)
        {
            if (Armed && data.EntityType.ClrType.Name == entityName)
            {
                Materialized++;
                request.Cancel();
            }

            return entity;
        }
    }

    [Test, Property("Requirement", "review-storage-failures")]
    public async Task BeginRegistrationAsync_LimitedHostWhoseCatalogCannotBeRead_ReportsTheStoreAsUnavailable()
    {
        // Arrange
        Store store = await Sut;
        var catalog = new UnreadableCatalog();
        var storage = new SqliteFindingStorageService(store.UnitOfWork, catalog, catalog);

        // Act
        Func<Task> act = () =>
            storage.BeginRegistrationAsync(new OperationKey("operation"), CatalogSeed.Repository, Token);

        // Assert
        ReviewStorageException error = (await Assert.That(act).ThrowsExactly<ReviewStorageException>())!;

        await Assert.That(error.Failure).IsEqualTo(ReviewStorageFailure.Unavailable);
        await Assert.That(error.InnerException).IsTypeOf<SqliteException>();
    }

    [Test, Property("Requirement", "review-storage-failures")]
    public async Task BeginRegistrationAsync_RepositoryOutsideTheHostLimit_IsRefusedWithoutTheWriterLock()
    {
        // Arrange
        Store store = await Sut;
        var catalog = new LimitedEmptyCatalog();
        var storage = new SqliteFindingStorageService(store.UnitOfWork, catalog, catalog);
        // Another writer holds the lock for the whole call. A refusal that asked for the lock would wait for it and fail.
        await using ReviewsDbContext holder = store.CreateContext();
        await holder.Database.OpenConnectionAsync(Token);
        await using SqliteTransaction held = ((SqliteConnection)holder.Database.GetDbConnection()).BeginTransaction(deferred: false);

        // Act
        Func<Task> act = () =>
            storage.BeginRegistrationAsync(new OperationKey("operation"), CatalogSeed.Repository, Token);

        // Assert
        await Assert.That(act).ThrowsExactly<ReviewValidationException>();
    }

    [Test, Property("Requirement", "module-composition")]
    public async Task AddReviewsPersistence_ReturnsTheCollectionAndRejectsABlankPath()
    {
        // Arrange
        var services = new ServiceCollection();

        // Act
        IServiceCollection actual = services.AddReviewsPersistence(Path.Combine(Path.GetTempPath(), "unused.db"));

        // Assert
        await Assert.That(actual).IsSameReferenceAs(services);
        await Assert.That(() => services.AddReviewsPersistence(" ")).ThrowsExactly<ArgumentException>();
    }

    private static RegisterFlag Flag(string id) => new(id, CatalogSeed.Workspace, CatalogSeed.Repository, "Flag title", "Flag description",
        "Raiser", ReviewTestData.Source.Commit, new EvidencePayload(new("Flag reporter")), SeverityLevel.Low, "Flag report\nsecond line", Branch: ReviewTestData.Source.Branch);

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

        private Store(string path, IInterceptor? interceptor)
        {
            _path = path;
            _factory = new Factory(path, interceptor);
            UnitOfWork = new ReviewsUnitOfWork(_factory);
            var catalog = new SqliteWorkspaceCatalogQueryService(path);
            var clock = new Clock(Now);
            FindingStorage = new SqliteFindingStorageService(UnitOfWork, catalog, catalog);
            FlagStorage = new SqliteFlagStorageService(UnitOfWork);
            DecisionStorage = new SqliteFlagDecisionStorageService(UnitOfWork, catalog);
            Reviews = new SqlitePullRequestReviewStorageService(UnitOfWork, catalog, catalog);
            Targets = new SqliteFindingPublicationTargetReader(UnitOfWork, catalog);
            var publication = new PublicationPolicy(new GitHubPublicationIdentity());
            Publications = new SqliteFindingCommentPublicationStorage(UnitOfWork, publication);
            Issues = new SqliteFindingIssuePublicationStorage(UnitOfWork, publication);
            Query = new SqliteReviewQueryService(UnitOfWork, catalog, catalog);
            Findings = new FindingService(FindingStorage, catalog, clock);
            Flags = new FlagRegistrationService(FlagStorage, catalog, clock, LocalOnlyHostedCommitVerifier.Instance);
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

        internal static async Task<Store> CreateAsync(TemporaryDirectory directory, bool migrate = true, IInterceptor? interceptor = null)
        {
            string path = Path.Combine(directory.Path, "reviews.db");
            if (migrate)
            {
                await Epic.Testing.TestDatabase.CreateAsync(path, Token);
                await CatalogSeed.EnsureRepositoryAsync(path, cancellationToken: Token);
                await CatalogSeed.EnsureRepositoryAsync(path, GoldenRepository, Token);
            }
            else
            {
                // An empty SQLite file: it opens, and every table is missing.
                await using var connection = new SqliteConnection(EpicDatabase.ConnectionString(path));
                await connection.OpenAsync(Token);
            }

            return new Store(path, interceptor);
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

    private sealed class Factory(string path, IInterceptor? interceptor) : IDbContextFactory<ReviewsDbContext>
    {
        private int _tracked;

        // Counts every row that a context of the adapters starts tracking.
        internal int Tracked => Volatile.Read(ref _tracked);

        public ReviewsDbContext CreateDbContext()
        {
            ReviewsDbContext context = interceptor is null ? ReviewsDbContext.Create(path)
                : new(new DbContextOptionsBuilder<ReviewsDbContext>().UseSqlite(EpicDatabase.ConnectionString(path)).AddInterceptors(interceptor).Options);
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

        public RepositoryRegistration? FindRepository(Guid repositoryId, CancellationToken cancellationToken = default) =>
            throw new WorkspaceStorageException(false, Locked());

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
