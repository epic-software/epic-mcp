using Epic.Connectors.Ado;
using Epic.Connectors.Ado.PullRequests;
using Epic.Reviews.Contracts.Comments;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Testing;
using Microsoft.TeamFoundation.Policy.WebApi;
using Microsoft.TeamFoundation.SourceControl.WebApi;
using Microsoft.VisualStudio.Services.Common;
using Microsoft.VisualStudio.Services.WebApi;
using Newtonsoft.Json.Linq;

namespace Epic.Connectors.Tests;

/// <summary>
/// Pins origin parsing, preview mapping, diff counting and the detail read of the Azure DevOps pull request
/// service.
/// </summary>
[Property("Requirement", "labs-workspace-pull-requests")]
public sealed class AdoPullRequestTests : IDisposable
{
    private readonly Git _git = new();
    private IPullRequestQueryService Sut => CreateService(_git);
    public void Dispose() => _git.Dispose();

    /// <summary>
    /// Parses HTTPS and SSH clone URLs into organization, project and repository, and decodes escaped names.
    /// </summary>
    [Test]
    [Arguments("https://user@dev.azure.com/organization/My%20Project/_git/Repo%20Name", "https://dev.azure.com/organization", "My Project", "Repo Name")]
    [Arguments("git@ssh.dev.azure.com:v3/organization/Project/Repository", "https://dev.azure.com/organization", "Project", "Repository")]
    [Arguments("ssh://git@ssh.dev.azure.com/v3/organization/Project/Repository", "https://dev.azure.com/organization", "Project", "Repository")]
    [Arguments("https://organization.visualstudio.com/Project/_git/Repository", "https://organization.visualstudio.com/", "Project", "Repository")]
    public async Task Origin_ResolvesProviderAddressWithoutCheckoutLabels(string remote, string organization, string project, string repository)
    {
        // Arrange

        // Act
        var actual = AdoRepositoryAddress.TryParse(remote, out AdoRepositoryAddress? address);

        // Assert
        await Assert.That(actual).IsTrue();
        await Assert.That(address!.OrganizationUrl).IsEqualTo(new Uri(organization));
        await Assert.That(address.Project).IsEqualTo(project);
        await Assert.That(address.Repository).IsEqualTo(repository);
    }

    /// <summary>
    /// Refuses GitHub, a path without <c>_git</c> or with extra segments, a lookalike host, a host nested below
    /// <c>visualstudio.com</c>, plain HTTP, a local path and no origin at all.
    /// </summary>
    [Test]
    [Arguments("https://github.com/organization/repository")]
    [Arguments("https://dev.azure.com/organization/project/repository")]
    [Arguments("https://dev.azure.com/organization/project/_git/repository/extra")]
    [Arguments("https://dev.azure.com.evil.test/organization/project/_git/repository")]
    [Arguments("https://nested.organization.visualstudio.com/project/_git/repository")]
    [Arguments("https://visualstudio.com/project/_git/repository")]
    [Arguments("http://dev.azure.com/organization/project/_git/repository")]
    [Arguments("git@ssh.dev.azure.com:v3/organization/project")]
    [Arguments("git@ssh.dev.azure.com:v3/organization/project/_git/repository")]
    [Arguments("C:/repository")]
    [Arguments("")]
    [Arguments(null)]
    public async Task Origin_RejectsNonAzureOrigins(string? remote)
    {
        // Arrange

        // Act
        var actual = AdoRepositoryAddress.TryParse(remote, out AdoRepositoryAddress? address);

        // Assert
        await Assert.That(actual).IsFalse();
        await Assert.That(address).IsNull();
    }

    /// <summary>
    /// Gives every alias of one origin the same canonical identity and keeps the provider's description and
    /// author.
    /// </summary>
    /// <param name="remote">One supported clone URL spelling for the same provider repository.</param>
    /// <param name="connectionOrganization">The exact admitted origin URL passed to the SDK connection factory.</param>
    [Test]
    [Arguments("https://dev.azure.com/ORGANIZATION/Project/_git/Repository", "https://dev.azure.com/ORGANIZATION")]
    [Arguments("https://organization.visualstudio.com/Project/_git/Repository", "https://organization.visualstudio.com/")]
    [Arguments("git@ssh.dev.azure.com:v3/organization/Project/Repository", "https://dev.azure.com/organization")]
    public async Task Preview_KeepsProviderTextAndCanonicalIdentityAcrossOriginAliases(string remote, string connectionOrganization)
    {
        // Arrange
        IPullRequestQueryService service = CreateService(_git, organization: new Uri("https://dev.azure.com/organization"), connectionOrganization: new Uri(connectionOrganization));
        PullRequestPreviewDto preview = await service.GetAsync(remote,
            new(new("ado", "https://dev.azure.com/organization", _git.RepositoryId.ToString("D")), "number:42"), CancellationToken.None);

        // Act
        PullRequestSnapshotDto actual = preview.Observation;

        // Assert
        await Assert.That(preview.Description).IsEqualTo("Provider description");
        await Assert.That(actual.CreatedBy).IsEqualTo("Author");
        await Assert.That(actual.Identity).IsEqualTo(new PullRequestLocatorDto(new("ado", "https://dev.azure.com/organization", _git.RepositoryId.ToString("D")), "number:42"));
        await Assert.That(actual.SourceRepository).IsEqualTo(actual.TargetRepository);
        await Assert.That(actual.TargetRepository.Organization).IsEqualTo("https://dev.azure.com/organization");
        await Assert.That(AdoRepositoryAddress.TryParse(remote, out AdoRepositoryAddress? address)).IsTrue();
        await Assert.That(actual.WebUrl!.AbsoluteUri).IsEqualTo(address!.OrganizationUrl.AbsoluteUri.TrimEnd('/') + "/Project/_git/Repository/pullrequest/42");
    }

    /// <summary>
    /// Pages active pull requests by 100 and keeps repository ids, draft flag, branch name and UTC dates.
    /// </summary>
    [Test]
    public async Task List_RequestsActivePagesAndKeepsProviderIdentityDraftAndDates()
    {
        // Arrange
        IPullRequestQueryService service = Sut;
        using var cancellation = new CancellationTokenSource();
        _git.Signal = cancellation.Token;

        // Act
        PullRequestSnapshotDto[] pulls = (await service.ListActiveAsync(AdoTestApi.Origin, cancellation.Token)).Select(item => item.Observation).ToArray();

        // Assert
        await Assert.That(_git.Offsets).IsEquivalentTo(new[] { 0, 100 }, CollectionOrdering.Matching);
        await Assert.That(pulls.Length).IsEqualTo(101);
        await Assert.That(pulls[0].Number).IsEqualTo(101);
        await Assert.That(pulls[0].TargetRepository.NativeRepositoryId).IsEqualTo(_git.RepositoryId.ToString("D"));
        await Assert.That(pulls[0].SourceRepository!.NativeRepositoryId).IsEqualTo(_git.RepositoryId.ToString("D"));
        await Assert.That(pulls[0].IsDraft).IsTrue();
        await Assert.That(pulls[0].SourceRefName).IsEqualTo("refs/heads/fix");
        await Assert.That(pulls[0].CreatedAtUtc!.Value.Offset).IsEqualTo(TimeSpan.Zero);
        await Assert.That(pulls[0].ClosedAtUtc).IsNull();
    }

    /// <summary>
    /// Reads one pull request with a single call and no list request, under the caller's token.
    /// </summary>
    [Test]
    public async Task Read_RequestsOnlyTheSelectedMetadataAndPassesCancellation()
    {
        // Arrange
        IPullRequestQueryService service = Sut;
        using var cancellation = new CancellationTokenSource();
        _git.Signal = cancellation.Token;

        // Act
        var actual = (await service.GetAsync(AdoTestApi.Origin, AdoTestApi.Identity, cancellation.Token)).Observation.Number;

        // Assert
        await Assert.That(actual).IsEqualTo(42);
        await Assert.That(_git.Offsets).IsEmpty();
        await Assert.That(_git.ReadCount).IsEqualTo(1);
    }

    /// <summary>
    /// Counts the overlap of an edit block as modified and only the surplus as added or removed. Unchanged
    /// context counts as nothing.
    /// </summary>
    [Test]
    public async Task TextDiff_CountsEditsOnceAndKeepsExtraLinesAndUnchangedContextSeparate()
    {
        // Arrange
        _git.DiffBlocks =
        [
            new() { ChangeType = LineDiffBlockChangeType.None, OriginalLinesCount = 100, ModifiedLinesCount = 100 },
            new() { ChangeType = LineDiffBlockChangeType.Add, ModifiedLinesCount = 4 },
            new() { ChangeType = LineDiffBlockChangeType.Delete, OriginalLinesCount = 3 },
            new() { ChangeType = LineDiffBlockChangeType.Edit, OriginalLinesCount = 2, ModifiedLinesCount = 5 },
            new() { ChangeType = LineDiffBlockChangeType.Edit, OriginalLinesCount = 6, ModifiedLinesCount = 4 }
        ];

        // Act
        PullRequestChangeDto change = (await Sut.GetDetailsAsync(AdoTestApi.Origin, AdoTestApi.Identity, CancellationToken.None)).Evidence.Changes[0];

        // Assert
        await Assert.That(change.AddedLines).IsEqualTo(7);
        await Assert.That(change.ModifiedLines).IsEqualTo(6);
        await Assert.That(change.RemovedLines).IsEqualTo(5);
        await Assert.That(change.Path).IsEqualTo("/file-1.cs");
    }

    /// <summary>
    /// Requests file diffs in batches of at most ten.
    /// </summary>
    [Test]
    public async Task Detail_BatchesFileDiffsWithinTheAzureDevOpsLimit()
    {
        // Arrange
        using var cancellation = new CancellationTokenSource();
        _git.Signal = cancellation.Token;

        // Act
        IReadOnlyList<PullRequestChangeDto> changes = (await Sut.GetDetailsAsync(AdoTestApi.Origin, AdoTestApi.Identity, cancellation.Token)).Evidence.Changes;

        // Assert
        await Assert.That(_git.DiffBatches).IsEquivalentTo(new[] { 10, 1 }, CollectionOrdering.Matching);
        await Assert.That(changes.Count).IsEqualTo(11);
        await Assert.That(changes[^1].Path).IsEqualTo("/file-11.cs");
    }

    /// <summary>
    /// Retries a rejected batch file by file and returns the failing file without line counts.
    /// </summary>
    [Test]
    public async Task Detail_KeepsFilesWhenAzureDevOpsRejectsOneDiff()
    {
        // Arrange
        _git.MissingDiffPath = "/file-2.cs";

        // Act
        IReadOnlyList<PullRequestChangeDto> changes = (await Sut.GetDetailsAsync(AdoTestApi.Origin, AdoTestApi.Identity, CancellationToken.None)).Evidence.Changes;

        // Assert
        await Assert.That(changes.Count).IsEqualTo(11);
        await Assert.That(changes[1].AddedLines).IsNull();
        foreach (PullRequestChangeDto? change in changes.Where(change => change.Path != _git.MissingDiffPath))
        {
            await Assert.That(change.AddedLines).IsEqualTo(1);
        }
        await Assert.That(_git.DiffBatches).IsEquivalentTo(new[] { 10 }.Concat(Enumerable.Repeat(1, 11)), CollectionOrdering.Matching);
    }

    /// <summary>
    /// Reports a deleted file under its original path and drops change entries that have no path at all.
    /// </summary>
    [Test]
    public async Task Detail_UsesOriginalPathForDeletedFilesAndSkipsEntriesWithoutAPath()
    {
        // Arrange
        _git.ExtraChanges =
            [
                new() { Item = new GitItem(), OriginalPath = "/deleted.cs", ChangeType = VersionControlChangeType.Delete },
                new() { Item = new GitItem(), ChangeType = VersionControlChangeType.Delete }
            ];

        // Act
        IReadOnlyList<PullRequestChangeDto> changes = (await Sut.GetDetailsAsync(AdoTestApi.Origin, AdoTestApi.Identity, CancellationToken.None)).Evidence.Changes;

        // Assert
        await Assert.That(changes.Count).IsEqualTo(12);
        PullRequestChangeDto deleted = await Assert.That(changes.Where(change => change.ChangeType == "Delete")).HasSingleItem();
        await Assert.That(deleted.Path).IsEqualTo("/deleted.cs");
        await Assert.That(_git.DiffPaths).Contains("/deleted.cs");
    }

    /// <summary>
    /// Counts active and resolved threads separately, and every comment and reply once.
    /// </summary>
    [Test]
    public async Task Detail_CountsCommentsAndRepliesAcrossThreadStatuses()
    {
        // Arrange
        using var cancellation = new CancellationTokenSource();
        _git.Signal = cancellation.Token;
        _git.Threads =
            [
                new() { Status = CommentThreadStatus.Active, Comments =
                [
                    new() { Id = 1, CommentType = CommentType.Text },
                    new() { Id = 2, ParentCommentId = 1, CommentType = CommentType.Text },
                    new() { Id = 3, ParentCommentId = 1, CommentType = CommentType.Text, IsDeleted = true }
                ] },
                new() { Status = CommentThreadStatus.Fixed, Comments = [new() { CommentType = CommentType.Text }] },
                new() { Status = CommentThreadStatus.Unknown, Comments = [new() { CommentType = CommentType.CodeChange }] },
                new() { Status = CommentThreadStatus.Active, Comments = [new() { CommentType = CommentType.System }] },
                new() { Status = CommentThreadStatus.Active, IsDeleted = true, Comments = [new() { CommentType = CommentType.Text }] },
                new() { Status = CommentThreadStatus.Active },
                new() { Status = CommentThreadStatus.Active, Comments = [new() { CommentType = CommentType.Text, IsDeleted = true }] },
                new() { Status = CommentThreadStatus.Fixed, Comments = [new() { CommentType = CommentType.Text, IsDeleted = true }] }
            ];

        // Act
        PullRequestEvidenceDto counts = (await Sut.GetDetailsAsync(AdoTestApi.Origin, AdoTestApi.Identity, cancellation.Token)).Evidence;

        // Assert
        await Assert.That(counts.ActiveThreads).IsEqualTo(1);
        await Assert.That(counts.ResolvedThreads).IsEqualTo(1);
        await Assert.That(counts.CommentCount).IsEqualTo(4);
    }

    /// <summary>
    /// Reports zero comments, not null, when there are no threads.
    /// </summary>
    [Test]
    public async Task Detail_ReportsZeroCommentsForAnEmptyPullRequest()
    {
        // Arrange

        // Act
        PullRequestEvidenceDto counts = (await Sut.GetDetailsAsync(AdoTestApi.Origin, AdoTestApi.Identity, CancellationToken.None)).Evidence;

        // Assert
        await Assert.That(counts.CommentCount).IsEqualTo(0);
    }

    /// <summary>
    /// Reads the summary twice and returns evidence when both reads and the latest iteration agree on the
    /// commits.
    /// </summary>
    [Test]
    public async Task Detail_ReturnsEvidenceOnlyWhenSummaryAndIterationRemainOnTheSameCommits()
    {
        // Arrange
        IPullRequestQueryService service = Sut;

        // Act
        PullRequestEvidenceDto result = (await service.GetDetailsAsync(AdoTestApi.Origin, AdoTestApi.Identity, CancellationToken.None)).Evidence;

        // Assert
        await Assert.That(_git.ReadCount).IsEqualTo(2);
        await Assert.That((result.Commits.Single()).Id).IsEqualTo("head");
        await Assert.That(result.Changes.Length).IsEqualTo(11);
    }

    /// <summary>
    /// Fails as a stale revision when a push lands between the two reads or the iteration disagrees with the
    /// summary.
    /// </summary>
    [Test]
    [Arguments("source")]
    [Arguments("target")]
    [Arguments("iteration")]
    [Arguments("iteration-number")]
    [Arguments("missing-head")]
    [Arguments("missing-iteration")]
    public async Task Detail_RejectsAConcurrentPushOrAnIterationThatDisagreesWithTheSummary(string change)
    {
        // Arrange
        _git.SourceHeads = change == "source" ? ["head", "pushed"] : change == "missing-head" ? [""] : ["head"];
        _git.TargetHeads = change == "target" ? ["target", "advanced"] : ["target"];
        _git.IterationHead = change == "iteration" ? "pushed" : "head";
        _git.IterationIds = change == "iteration-number" ? [1, 2] : change == "missing-iteration" ? [null] : [1];
        IPullRequestQueryService service = Sut;

        // Act
        Func<Task> act = () =>
            service.GetDetailsAsync(AdoTestApi.Origin, AdoTestApi.Identity, CancellationToken.None);

        // Assert
        PullRequestAccessException failure = (await Assert.That(act).ThrowsExactly<PullRequestAccessException>())!;
        await Assert.That(failure.Message).Contains("Retry the read");
        await Assert.That(failure.Kind).IsEqualTo(PullRequestFailureKind.StaleRevision);
    }

    /// <summary>
    /// Accepts a target branch that moved past the iteration's target, as long as both reads see the same head.
    /// </summary>
    [Test]
    public async Task Detail_AStableAdvancedTargetDoesNotInvalidateTheHistoricalIterationTarget()
    {
        // Arrange
        _git.TargetHeads = ["advanced"];
        IPullRequestQueryService service = Sut;

        // Act
        PullRequestEvidenceDto result = (await service.GetDetailsAsync(AdoTestApi.Origin, AdoTestApi.Identity, CancellationToken.None)).Evidence;

        // Assert
        await Assert.That(result.Changes.Length).IsEqualTo(11);
        await Assert.That(_git.ReadCount).IsEqualTo(2);
    }

    /// <summary>
    /// Takes the highest minimum approver count among blocking policies of that type and keeps all four
    /// evaluations as evidence.
    /// </summary>
    [Test]
    public async Task Policies_UsesTheStrictestBlockingMinimumAndPreservesOtherPolicyEvidence()
    {
        // Arrange
        var minimum = Guid.Parse("fa4e907d-c16b-4a4c-9dfa-4906e5d171dd");
        PolicyEvaluationRecord Evaluation(Guid type, bool blocking, int count) => new()
        {
            Configuration = new()
            {
                Type = new() { Id = type, DisplayName = "Policy" },
                IsBlocking = blocking,
                Settings = new JObject { ["minimumApproverCount"] = count }
            },
            Status = PolicyEvaluationStatus.Approved
        };
        using var policy = new AdoTestPolicy
        {
            Evaluations = [
            Evaluation(minimum, true, 2), Evaluation(minimum, true, 3),
            Evaluation(minimum, false, 9), Evaluation(new Guid("aab860d2-b4e3-45c5-aeae-18765af2e71e"), true, 8)]
        };

        // Act
        PullRequestEvidenceDto result = (await CreateService(_git, policy).GetDetailsAsync(AdoTestApi.Origin, AdoTestApi.Identity, CancellationToken.None)).Evidence;

        // Assert
        await Assert.That(result.RequiredApprovals).IsEqualTo(3);
        await Assert.That(result.Policies.Length).IsEqualTo(4);
        foreach (PullRequestPolicyDto evaluation in result.Policies)
        {
            await Assert.That(evaluation.Status).IsEqualTo("Approved");
        }

    }

    /// <summary>
    /// Reports <c>Unknown</c> for an evaluation the provider returns without a status.
    /// </summary>
    [Test]
    public async Task Project_EvaluationWithoutStatus_ReportsUnknownStatus()
    {
        // Arrange
        var evaluation = new PolicyEvaluationRecord
        {
            Configuration = new() { Type = new() { Id = new Guid("43b2f409-82d8-48a2-a948-ac5591b10629"), DisplayName = "Policy" }, Settings = new JObject() }
        };

        using var policy = new AdoTestPolicy { Evaluations = [evaluation] };
        PullRequestEvidenceDto result = (await CreateService(_git, policy).GetDetailsAsync(AdoTestApi.Origin, AdoTestApi.Identity, CancellationToken.None)).Evidence;

        // Act
        var actual = (result.Policies.Single()).Status;

        // Assert
        await Assert.That(actual).IsEqualTo("Unknown");
    }

    /// <summary>
    /// Keeps an absent minimum distinct from a zero approval threshold through the public detail contract.
    /// </summary>
    [Test]
    public async Task Detail_NoPolicies_ReturnsAbsentApprovalThreshold()
    {
        // Arrange
        using var policy = new AdoTestPolicy { Evaluations = [] };

        // Act
        PullRequestEvidenceDto result = (await CreateService(_git, policy).GetDetailsAsync(AdoTestApi.Origin, AdoTestApi.Identity, CancellationToken.None)).Evidence;

        // Assert
        await Assert.That(result.Policies).IsEmpty();
        await Assert.That(result.RequiredApprovals).IsNull();
    }

    /// <summary>
    /// Reports a pull request without its repository or its author as an invalid response in all three
    /// queries, where it used to end in a null reference.
    /// </summary>
    [Test]
    [Arguments("repository")]
    [Arguments("author")]
    public async Task Queries_PullRequestWithoutRequiredFacts_ReportInvalidResponse(string defect)
    {
        // Arrange
        _git.Defect = defect;
        IPullRequestQueryService service = Sut;

        // Act
        Func<Task>[] queries =
        [
            () => service.ListActiveAsync(AdoTestApi.Origin, CancellationToken.None),
            () => service.GetAsync(AdoTestApi.Origin, AdoTestApi.Identity, CancellationToken.None),
            () => service.GetDetailsAsync(AdoTestApi.Origin, AdoTestApi.Identity, CancellationToken.None)
        ];

        // Assert
        foreach (Func<Task> query in queries)
        {
            PullRequestAccessException failure = (await Assert.That(query).ThrowsExactly<PullRequestAccessException>())!;
            await Assert.That(failure.Kind).IsEqualTo(PullRequestFailureKind.InvalidResponse);
        }
    }

    /// <summary>
    /// Reports evidence the provider returns in a shape that cannot be read as an invalid response: a missing
    /// project, a commit without author, an empty thread, iteration, change or diff entry, and a policy
    /// evaluation without its configuration.
    /// </summary>
    [Test]
    [Arguments("project")]
    [Arguments("commit-author")]
    [Arguments("threads")]
    [Arguments("iterations")]
    [Arguments("change")]
    [Arguments("diff")]
    [Arguments("policy")]
    public async Task Detail_MalformedEvidence_ReportsInvalidResponse(string defect)
    {
        // Arrange
        _git.Defect = defect;
        using var policy = new AdoTestPolicy();
        if (defect == "policy")
        {
            policy.Evaluations = [new PolicyEvaluationRecord()];
        }

        // Act
        Func<Task> act = () =>
            CreateService(_git, policy).GetDetailsAsync(AdoTestApi.Origin, AdoTestApi.Identity, CancellationToken.None);

        // Assert
        PullRequestAccessException failure = (await Assert.That(act).ThrowsExactly<PullRequestAccessException>())!;

        await Assert.That(failure.Kind).IsEqualTo(PullRequestFailureKind.InvalidResponse);
    }

    /// <summary>
    /// Stops reading changed files when the provider repeats a page instead of advancing, and reports an
    /// invalid response.
    /// </summary>
    [Test]
    public async Task Detail_ChangePagesThatDoNotAdvance_ReportInvalidResponseInsteadOfReadingForever()
    {
        // Arrange
        _git.Defect = "cursor";

        // Act
        Func<Task> act = () =>
            Sut.GetDetailsAsync(AdoTestApi.Origin, AdoTestApi.Identity, CancellationToken.None);

        // Assert
        PullRequestAccessException failure = (await Assert.That(act).ThrowsExactly<PullRequestAccessException>())!;

        await Assert.That(failure.Kind).IsEqualTo(PullRequestFailureKind.InvalidResponse);
        await Assert.That(_git.ChangeReads).IsEqualTo(2);
    }

    /// <summary>
    /// Ignores a minimum approver count that is no whole number, instead of failing the detail read.
    /// </summary>
    [Test]
    public async Task Policies_MinimumThatIsNoNumber_ReportsNoThreshold()
    {
        // Arrange
        var evaluation = new PolicyEvaluationRecord
        {
            Configuration = new()
            {
                Type = new() { Id = new Guid("fa4e907d-c16b-4a4c-9dfa-4906e5d171dd"), DisplayName = "Minimum reviewers" },
                IsBlocking = true,
                Settings = new JObject { ["minimumApproverCount"] = "two" }
            },
            Status = PolicyEvaluationStatus.Approved
        };
        using var policy = new AdoTestPolicy { Evaluations = [evaluation] };

        // Act
        PullRequestEvidenceDto result = (await CreateService(_git, policy).GetDetailsAsync(AdoTestApi.Origin, AdoTestApi.Identity, CancellationToken.None)).Evidence;

        // Assert
        await Assert.That(result.RequiredApprovals).IsNull();
        await Assert.That(result.Policies).HasSingleItem();
    }

    private static IPullRequestQueryService CreateService(Git git, AdoTestPolicy? policy = null, Uri? organization = null, Uri? connectionOrganization = null) =>
        FixedProviderCredentials.CreateAdo(_ => ValueTask.FromResult<Uri?>(organization ?? new Uri("https://dev.azure.com/example")), () => "test-token",
            createConnection: (selected, token) =>
            {
                return new SdkConnection(git, policy);
            }).PullRequests;

    private sealed class SdkConnection(Git git, AdoTestPolicy? supplied) : IAdoConnection, IAdoPullRequestCommitPages
    {
        private readonly AdoTestPolicy _policy = supplied ?? new();
        public async Task<T> GetClientAsync<T>(CancellationToken token) where T : VssHttpClientBase
        {
            await Assert.That(token.CanBeCanceled).IsTrue();
            await Assert.That(token.IsCancellationRequested).IsEqualTo(git.Signal.IsCancellationRequested);
            _policy.Signal = token;
            VssHttpClientBase client = typeof(T) == typeof(GitHttpClient) ? git
                : typeof(T) == typeof(PolicyHttpClient) ? _policy.Client
                : throw new InvalidOperationException("Unexpected SDK client.");
            return (T)client;
        }

        public async Task<AdoPullRequestCommitPage> ReadCommitPageAsync(string project, string repository, int pullRequest,
            string? continuationToken, CancellationToken cancellationToken) =>
            AdoTestApi.ProjectCommits(await git.GetPullRequestCommitsAsync(project, repository, pullRequest, cancellationToken: cancellationToken));

        public void Dispose()
        {
            if (supplied is null)
            {
                _policy.Dispose();
            }
        }
    }

    private sealed class Git() : GitHttpClient(new Uri("https://dev.azure.com/example"), new VssBasicCredential("", "test"))
    {
        internal Guid RepositoryId { get; } = AdoTestApi.RepositoryId;
        internal List<int> Offsets { get; } = [];
        internal List<int> DiffBatches { get; } = [];
        internal List<string> DiffPaths { get; } = [];
        internal GitPullRequestChange[] ExtraChanges { get; set; } = [];
        internal string? MissingDiffPath { get; set; }
        internal CancellationToken Signal { get; set; }
        internal int ReadCount { get; private set; }
        internal string[] SourceHeads { get; set; } = ["head"];
        internal string[] TargetHeads { get; set; } = ["target"];
        internal string IterationHead { get; set; } = "head";
        internal int?[] IterationIds { get; set; } = [1];
        private int _iterationReads;
        internal List<GitPullRequestCommentThread> Threads { get; set; } = [];
        internal LineDiffBlock[] DiffBlocks { get; set; } = [new() { ChangeType = LineDiffBlockChangeType.Add, ModifiedLinesCount = 1 }];

        /// <summary>
        /// Names the one thing this provider answers in a shape that cannot be read.
        /// </summary>
        internal string? Defect { get; set; }
        internal int ChangeReads { get; private set; }

        public override async Task<List<GitPullRequest>> GetPullRequestsAsync(string project, string repositoryId, GitPullRequestSearchCriteria searchCriteria,
            int? maxCommentLength = null, int? skip = null, int? top = null, object? userState = null, CancellationToken cancellationToken = default)
        {
            await Assert.That(project).IsEqualTo("Project");
            await Assert.That(repositoryId).IsEqualTo("Repository");
            await Assert.That(cancellationToken.CanBeCanceled).IsTrue();
            await Assert.That(cancellationToken.IsCancellationRequested).IsEqualTo(Signal.IsCancellationRequested);
            await Assert.That(searchCriteria.Status).IsEqualTo(PullRequestStatus.Active);
            await Assert.That(top).IsEqualTo(100);
            Offsets.Add(skip!.Value);
            return Enumerable.Range(skip.Value + 1, Math.Min(100, 101 - skip.Value)).Select(Pull).ToList();
        }

        public override async Task<GitPullRequest> GetPullRequestAsync(string project, string repositoryId, int pullRequestId,
            int? maxCommentLength = null, int? skip = null, int? top = null, bool? includeCommits = null,
            bool? includeWorkItemRefs = null, object? userState = null, CancellationToken cancellationToken = default)
        {
            await Assert.That(project).IsEqualTo("Project");
            await Assert.That(repositoryId).IsEqualTo("Repository");
            await Assert.That(cancellationToken.CanBeCanceled).IsTrue();
            await Assert.That(cancellationToken.IsCancellationRequested).IsEqualTo(Signal.IsCancellationRequested);
            ReadCount++;
            return Pull(pullRequestId);
        }

        public override Task<List<GitCommitRef>> GetPullRequestCommitsAsync(string project, string repositoryId, int pullRequestId,
            object? userState = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(new List<GitCommitRef>
            {
                new() { CommitId = "head", Author = Defect == "commit-author" ? null : new() { Name = "Author" }, Comment = "Change" }
            });

        public override async Task<List<GitPullRequestCommentThread>> GetThreadsAsync(string project, string repositoryId, int pullRequestId,
            int? iteration = null, int? baseIteration = null, object? userState = null, CancellationToken cancellationToken = default)
        {
            await Assert.That(project).IsEqualTo("Project");
            await Assert.That(repositoryId).IsEqualTo("Repository");
            await Assert.That(pullRequestId).IsEqualTo(42);
            await Assert.That(cancellationToken.CanBeCanceled).IsTrue();
            await Assert.That(cancellationToken.IsCancellationRequested).IsEqualTo(Signal.IsCancellationRequested);
            return Defect == "threads" ? [null!] : Threads;
        }

        public override Task<List<GitPullRequestIteration>> GetPullRequestIterationsAsync(string project, string repositoryId, int pullRequestId,
            bool? includeCommits = null, object? userState = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(Defect == "iterations" ? [null!] : new List<GitPullRequestIteration>
            {
                new() { Id = IterationIds[Math.Min(_iterationReads++, IterationIds.Length - 1)], CommonRefCommit = new() { CommitId = "base" }, SourceRefCommit = new() { CommitId = IterationHead },
                    TargetRefCommit = new() { CommitId = "target" } }
            });

        public override async Task<GitPullRequestIterationChanges> GetPullRequestIterationChangesAsync(string project, string repositoryId,
            int pullRequestId, int iterationId, int? top = null, int? skip = null, int? compareTo = null, object? userState = null,
            CancellationToken cancellationToken = default)
        {
            ChangeReads++;
            await Assert.That(ChangeReads).IsBetween(1, 3);
            return new GitPullRequestIterationChanges
            {
                ChangeEntries = Enumerable.Range(1, 11).Select(number => new GitPullRequestChange
                {
                    Item = new GitItem { Path = $"/file-{number}.cs" },
                    ChangeType = VersionControlChangeType.Edit
                }).Concat(ExtraChanges).Concat(Defect == "change" ? [null!] : Array.Empty<GitPullRequestChange>()).ToArray(),
                NextTop = Defect == "cursor" ? 11 : 0,
                NextSkip = Defect == "cursor" ? 11 : 0
            };
        }

        public override async Task<List<FileDiff>> GetFileDiffsAsync(FileDiffsCriteria fileDiffsCriteria, string project, string repositoryId,
            object? userState = null, CancellationToken cancellationToken = default)
        {
            await Assert.That(cancellationToken.CanBeCanceled).IsTrue();
            await Assert.That(cancellationToken.IsCancellationRequested).IsEqualTo(Signal.IsCancellationRequested);
            FileDiffParams[] files = fileDiffsCriteria.FileDiffParams.ToArray();
            await Assert.That(files.Length).IsBetween(1, 10);
            DiffBatches.Add(files.Length);
            DiffPaths.AddRange(files.Select(file => file.Path));
            if (files.Any(file => file.Path == MissingDiffPath))
            {
                throw new VssServiceException("VS403420: The item does not exist at the specified version.");
            }

            return Defect == "diff" ? [null!] : files.Select(file => new FileDiff
            {
                Path = file.Path,
                LineDiffBlocks = DiffBlocks
            }).ToList();
        }

        private GitPullRequest Pull(int number) => new()
        {
            PullRequestId = number,
            Title = "Fix " + number,
            Description = "Provider description",
            Status = PullRequestStatus.Active,
            IsDraft = true,
            CreatedBy = Defect == "author" ? null : new IdentityRef { DisplayName = "Author" },
            CreationDate = new DateTime(2026, 11, 5, 10, 0, 0, DateTimeKind.Utc),
            SourceRefName = "refs/heads/fix",
            TargetRefName = "refs/heads/main",
            LastMergeSourceCommit = new() { CommitId = SourceHeads[Math.Clamp(ReadCount - 1, 0, SourceHeads.Length - 1)] },
            LastMergeTargetCommit = new() { CommitId = TargetHeads[Math.Clamp(ReadCount - 1, 0, TargetHeads.Length - 1)] },
            Repository = Defect == "repository" ? null : new GitRepository
            {
                Id = RepositoryId,
                ProjectReference = Defect == "project" ? null : new() { Id = Guid.Parse("11111111-1111-1111-1111-111111111111") }
            }
        };
    }
}
