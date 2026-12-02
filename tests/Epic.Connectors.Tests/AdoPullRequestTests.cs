using Epic.Connectors.Ado;
using Epic.Connectors.Ado.PullRequests;
using Epic.Reviews.Contracts.Comments;
using Epic.Reviews.Contracts.PullRequests;
using Microsoft.TeamFoundation.Policy.WebApi;
using Microsoft.TeamFoundation.SourceControl.WebApi;
using Microsoft.VisualStudio.Services.Common;
using Microsoft.VisualStudio.Services.WebApi;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Epic.Connectors.Tests;

/// <summary>
/// Pins origin parsing, preview mapping, diff counting and the detail read of the Azure DevOps pull request
/// service.
/// </summary>
[Trait("Requirement", "labs-workspace-pull-requests")]
public sealed class AdoPullRequestTests
{
    /// <summary>
    /// Parses HTTPS and SSH clone URLs into organization, project and repository, and decodes escaped names.
    /// </summary>
    [Theory]
    [InlineData("https://user@dev.azure.com/organization/My%20Project/_git/Repo%20Name", "https://dev.azure.com/organization", "My Project", "Repo Name")]
    [InlineData("git@ssh.dev.azure.com:v3/organization/Project/Repository", "https://dev.azure.com/organization", "Project", "Repository")]
    [InlineData("ssh://git@ssh.dev.azure.com/v3/organization/Project/Repository", "https://dev.azure.com/organization", "Project", "Repository")]
    [InlineData("https://organization.visualstudio.com/Project/_git/Repository", "https://organization.visualstudio.com/", "Project", "Repository")]
    public void Origin_ResolvesProviderAddressWithoutCheckoutLabels(string remote, string organization, string project, string repository)
    {
        Assert.True(AdoRepositoryAddress.TryParse(remote, out AdoRepositoryAddress? address));
        Assert.Equal(new Uri(organization), address.OrganizationUrl);
        Assert.Equal(project, address.Project);
        Assert.Equal(repository, address.Repository);
    }

    /// <summary>
    /// Refuses GitHub, a path without <c>_git</c> or with extra segments, a lookalike host, a host nested below
    /// <c>visualstudio.com</c>, plain HTTP, a local path and no origin at all.
    /// </summary>
    [Theory]
    [InlineData("https://github.com/organization/repository")]
    [InlineData("https://dev.azure.com/organization/project/repository")]
    [InlineData("https://dev.azure.com/organization/project/_git/repository/extra")]
    [InlineData("https://dev.azure.com.evil.test/organization/project/_git/repository")]
    [InlineData("https://nested.organization.visualstudio.com/project/_git/repository")]
    [InlineData("https://visualstudio.com/project/_git/repository")]
    [InlineData("http://dev.azure.com/organization/project/_git/repository")]
    [InlineData("git@ssh.dev.azure.com:v3/organization/project")]
    [InlineData("git@ssh.dev.azure.com:v3/organization/project/_git/repository")]
    [InlineData("C:/repository")]
    [InlineData("")]
    [InlineData(null)]
    public void Origin_RejectsNonAzureOrigins(string? remote)
    {
        Assert.False(AdoRepositoryAddress.TryParse(remote, out AdoRepositoryAddress? address));
        Assert.Null(address);
    }

    /// <summary>
    /// Gives every alias of one origin the same canonical identity and keeps the provider's description and
    /// author.
    /// </summary>
    /// <param name="remote">One supported clone URL spelling for the same provider repository.</param>
    /// <param name="connectionOrganization">The exact admitted origin URL passed to the SDK connection factory.</param>
    [Theory]
    [InlineData("https://dev.azure.com/ORGANIZATION/Project/_git/Repository", "https://dev.azure.com/ORGANIZATION")]
    [InlineData("https://organization.visualstudio.com/Project/_git/Repository", "https://organization.visualstudio.com/")]
    [InlineData("git@ssh.dev.azure.com:v3/organization/Project/Repository", "https://dev.azure.com/organization")]
    public async Task Preview_KeepsProviderTextAndCanonicalIdentityAcrossOriginAliases(string remote, string connectionOrganization)
    {
        using var git = new Git();
        IPullRequestQueryService service = CreateService(git, organization: new Uri("https://dev.azure.com/organization"), connectionOrganization: new Uri(connectionOrganization));
        PullRequestPreviewDto preview = await service.GetAsync(remote,
            new(new("ado", "https://dev.azure.com/organization", git.RepositoryId.ToString("D")), "number:42"), CancellationToken.None);
        PullRequestSnapshotDto actual = preview.Observation;

        Assert.Equal("Provider description", preview.Description);
        Assert.Equal("Author", actual.CreatedBy);
        Assert.Equal(new PullRequestLocatorDto(new("ado", "https://dev.azure.com/organization", git.RepositoryId.ToString("D")), "number:42"), actual.Identity);
        Assert.Equal(actual.TargetRepository, actual.SourceRepository);
        Assert.Equal("https://dev.azure.com/organization", actual.TargetRepository.Organization);
        Assert.True(AdoRepositoryAddress.TryParse(remote, out AdoRepositoryAddress? address));
        Assert.Equal(address.OrganizationUrl.AbsoluteUri.TrimEnd('/') + "/Project/_git/Repository/pullrequest/42", actual.WebUrl!.AbsoluteUri);
    }

    /// <summary>
    /// Pages active pull requests by 100 and keeps repository ids, draft flag, branch name and UTC dates.
    /// </summary>
    [Fact]
    public async Task List_RequestsActivePagesAndKeepsProviderIdentityDraftAndDates()
    {
        using var git = new Git();
        IPullRequestQueryService service = CreateService(git);
        using var cancellation = new CancellationTokenSource();
        git.Signal = cancellation.Token;
        PullRequestSnapshotDto[] pulls = (await service.ListActiveAsync(AdoTestApi.Origin, cancellation.Token)).Select(item => item.Observation).ToArray();
        Assert.Equal(new[] { 0, 100 }, git.Offsets);
        Assert.Equal(101, pulls.Length);
        Assert.Equal(101, pulls[0].Number);
        Assert.Equal(git.RepositoryId.ToString("D"), pulls[0].TargetRepository.NativeRepositoryId);
        Assert.Equal(git.RepositoryId.ToString("D"), pulls[0].SourceRepository!.NativeRepositoryId);
        Assert.True(pulls[0].IsDraft);
        Assert.Equal("refs/heads/fix", pulls[0].SourceRefName);
        Assert.Equal(TimeSpan.Zero, pulls[0].CreatedAtUtc!.Value.Offset);
        Assert.Null(pulls[0].ClosedAtUtc);
    }

    /// <summary>
    /// Reads one pull request with a single call and no list request, under the caller's token.
    /// </summary>
    [Fact]
    public async Task Read_RequestsOnlyTheSelectedMetadataAndPassesCancellation()
    {
        using var git = new Git();
        IPullRequestQueryService service = CreateService(git);
        using var cancellation = new CancellationTokenSource();
        git.Signal = cancellation.Token;
        Assert.Equal(42, (await service.GetAsync(AdoTestApi.Origin, AdoTestApi.Identity, cancellation.Token)).Observation.Number);
        Assert.Empty(git.Offsets);
        Assert.Equal(1, git.ReadCount);
    }

    /// <summary>
    /// Counts the overlap of an edit block as modified and only the surplus as added or removed. Unchanged
    /// context counts as nothing.
    /// </summary>
    [Fact]
    public async Task TextDiff_CountsEditsOnceAndKeepsExtraLinesAndUnchangedContextSeparate()
    {
        using var git = new Git
        {
            DiffBlocks =
        [
            new() { ChangeType = LineDiffBlockChangeType.None, OriginalLinesCount = 100, ModifiedLinesCount = 100 },
            new() { ChangeType = LineDiffBlockChangeType.Add, ModifiedLinesCount = 4 },
            new() { ChangeType = LineDiffBlockChangeType.Delete, OriginalLinesCount = 3 },
            new() { ChangeType = LineDiffBlockChangeType.Edit, OriginalLinesCount = 2, ModifiedLinesCount = 5 },
            new() { ChangeType = LineDiffBlockChangeType.Edit, OriginalLinesCount = 6, ModifiedLinesCount = 4 }
        ]
        };
        PullRequestChangeDto change = (await CreateService(git).GetDetailsAsync(AdoTestApi.Origin, AdoTestApi.Identity, CancellationToken.None)).Evidence.Changes[0];

        Assert.Equal(7, change.AddedLines);
        Assert.Equal(6, change.ModifiedLines);
        Assert.Equal(5, change.RemovedLines);
        Assert.Equal("/file-1.cs", change.Path);
    }

    /// <summary>
    /// Requests file diffs in batches of at most ten.
    /// </summary>
    [Fact]
    public async Task Detail_BatchesFileDiffsWithinTheAzureDevOpsLimit()
    {
        using var git = new Git();
        using var cancellation = new CancellationTokenSource();
        git.Signal = cancellation.Token;
        IReadOnlyList<PullRequestChangeDto> changes = (await CreateService(git).GetDetailsAsync(AdoTestApi.Origin, AdoTestApi.Identity, cancellation.Token)).Evidence.Changes;

        Assert.Equal(new[] { 10, 1 }, git.DiffBatches);
        Assert.Equal(11, changes.Count);
        Assert.Equal("/file-11.cs", changes[^1].Path);
    }

    /// <summary>
    /// Retries a rejected batch file by file and returns the failing file without line counts.
    /// </summary>
    [Fact]
    public async Task Detail_KeepsFilesWhenAzureDevOpsRejectsOneDiff()
    {
        using var git = new Git { MissingDiffPath = "/file-2.cs" };
        IReadOnlyList<PullRequestChangeDto> changes = (await CreateService(git).GetDetailsAsync(AdoTestApi.Origin, AdoTestApi.Identity, CancellationToken.None)).Evidence.Changes;

        Assert.Equal(11, changes.Count);
        Assert.Null(changes[1].AddedLines);
        Assert.All(changes.Where(change => change.Path != git.MissingDiffPath), change => Assert.Equal(1, change.AddedLines));
        Assert.Equal(new[] { 10 }.Concat(Enumerable.Repeat(1, 11)), git.DiffBatches);
    }

    /// <summary>
    /// Reports a deleted file under its original path and drops change entries that have no path at all.
    /// </summary>
    [Fact]
    public async Task Detail_UsesOriginalPathForDeletedFilesAndSkipsEntriesWithoutAPath()
    {
        using var git = new Git
        {
            ExtraChanges =
            [
                new() { Item = new GitItem(), OriginalPath = "/deleted.cs", ChangeType = VersionControlChangeType.Delete },
                new() { Item = new GitItem(), ChangeType = VersionControlChangeType.Delete }
            ]
        };

        IReadOnlyList<PullRequestChangeDto> changes = (await CreateService(git).GetDetailsAsync(AdoTestApi.Origin, AdoTestApi.Identity, CancellationToken.None)).Evidence.Changes;

        Assert.Equal(12, changes.Count);
        PullRequestChangeDto deleted = Assert.Single(changes, change => change.ChangeType == "Delete");
        Assert.Equal("/deleted.cs", deleted.Path);
        Assert.Contains("/deleted.cs", git.DiffPaths);
    }

    /// <summary>
    /// Counts active and resolved threads separately, and every comment and reply once.
    /// </summary>
    [Fact]
    public async Task Detail_CountsCommentsAndRepliesAcrossThreadStatuses()
    {
        using var cancellation = new CancellationTokenSource();
        using var git = new Git
        {
            Signal = cancellation.Token,
            Threads =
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
            ]
        };

        PullRequestEvidenceDto counts = (await CreateService(git).GetDetailsAsync(AdoTestApi.Origin, AdoTestApi.Identity, cancellation.Token)).Evidence;

        Assert.Equal(1, counts.ActiveThreads);
        Assert.Equal(1, counts.ResolvedThreads);
        Assert.Equal(4, counts.CommentCount);
    }

    /// <summary>
    /// Reports zero comments, not null, when there are no threads.
    /// </summary>
    [Fact]
    public async Task Detail_ReportsZeroCommentsForAnEmptyPullRequest()
    {
        using var git = new Git();

        PullRequestEvidenceDto counts = (await CreateService(git).GetDetailsAsync(AdoTestApi.Origin, AdoTestApi.Identity, CancellationToken.None)).Evidence;

        Assert.Equal(0, counts.CommentCount);
    }

    /// <summary>
    /// Reads the summary twice and returns evidence when both reads and the latest iteration agree on the
    /// commits.
    /// </summary>
    [Fact]
    public async Task Detail_ReturnsEvidenceOnlyWhenSummaryAndIterationRemainOnTheSameCommits()
    {
        using var git = new Git();
        IPullRequestQueryService service = CreateService(git);
        PullRequestEvidenceDto result = (await service.GetDetailsAsync(AdoTestApi.Origin, AdoTestApi.Identity, CancellationToken.None)).Evidence;
        Assert.Equal(2, git.ReadCount);
        Assert.Equal("head", Assert.Single(result.Commits).Id);
        Assert.Equal(11, result.Changes.Length);
    }

    /// <summary>
    /// Fails as a stale revision when a push lands between the two reads or the iteration disagrees with the
    /// summary.
    /// </summary>
    [Theory]
    [InlineData("source")]
    [InlineData("target")]
    [InlineData("iteration")]
    [InlineData("iteration-number")]
    [InlineData("missing-head")]
    [InlineData("missing-iteration")]
    public async Task Detail_RejectsAConcurrentPushOrAnIterationThatDisagreesWithTheSummary(string change)
    {
        using var git = new Git
        {
            SourceHeads = change == "source" ? ["head", "pushed"] : change == "missing-head" ? [""] : ["head"],
            TargetHeads = change == "target" ? ["target", "advanced"] : ["target"],
            IterationHead = change == "iteration" ? "pushed" : "head",
            IterationIds = change == "iteration-number" ? [1, 2] : change == "missing-iteration" ? [null] : [1]
        };
        IPullRequestQueryService service = CreateService(git);
        PullRequestAccessException failure = await Assert.ThrowsAsync<PullRequestAccessException>(() =>
            service.GetDetailsAsync(AdoTestApi.Origin, AdoTestApi.Identity, CancellationToken.None));
        Assert.Contains("Retry the read", failure.Message);
        Assert.Equal(PullRequestFailureKind.StaleRevision, failure.Kind);
    }

    /// <summary>
    /// Accepts a target branch that moved past the iteration's target, as long as both reads see the same head.
    /// </summary>
    [Fact]
    public async Task Detail_AStableAdvancedTargetDoesNotInvalidateTheHistoricalIterationTarget()
    {
        using var git = new Git { TargetHeads = ["advanced"] };
        IPullRequestQueryService service = CreateService(git);

        PullRequestEvidenceDto result = (await service.GetDetailsAsync(AdoTestApi.Origin, AdoTestApi.Identity, CancellationToken.None)).Evidence;

        Assert.Equal(11, result.Changes.Length);
        Assert.Equal(2, git.ReadCount);
    }

    /// <summary>
    /// Takes the highest minimum approver count among blocking policies of that type and keeps all four
    /// evaluations as evidence.
    /// </summary>
    [Fact]
    public async Task Policies_UsesTheStrictestBlockingMinimumAndPreservesOtherPolicyEvidence()
    {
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
        using var git = new Git();
        using var policy = new AdoTestPolicy
        {
            Evaluations = [
            Evaluation(minimum, true, 2), Evaluation(minimum, true, 3),
            Evaluation(minimum, false, 9), Evaluation(new Guid("aab860d2-b4e3-45c5-aeae-18765af2e71e"), true, 8)]
        };
        PullRequestEvidenceDto result = (await CreateService(git, policy).GetDetailsAsync(AdoTestApi.Origin, AdoTestApi.Identity, CancellationToken.None)).Evidence;

        Assert.Equal(3, result.RequiredApprovals);
        Assert.Equal(4, result.Policies.Length);
        Assert.All(result.Policies, policy => Assert.Equal("Approved", policy.Status));

    }

    /// <summary>
    /// Reports <c>Unknown</c> for an evaluation the provider returns without a status.
    /// </summary>
    [Fact]
    public async Task Project_EvaluationWithoutStatus_ReportsUnknownStatus()
    {
        var evaluation = new PolicyEvaluationRecord
        {
            Configuration = new() { Type = new() { Id = new Guid("43b2f409-82d8-48a2-a948-ac5591b10629"), DisplayName = "Policy" }, Settings = new JObject() }
        };

        using var git = new Git();
        using var policy = new AdoTestPolicy { Evaluations = [evaluation] };
        PullRequestEvidenceDto result = (await CreateService(git, policy).GetDetailsAsync(AdoTestApi.Origin, AdoTestApi.Identity, CancellationToken.None)).Evidence;

        Assert.Equal("Unknown", Assert.Single(result.Policies).Status);
    }

    /// <summary>
    /// Keeps an absent minimum distinct from a zero approval threshold through the public detail contract.
    /// </summary>
    [Fact]
    public async Task Detail_NoPolicies_ReturnsAbsentApprovalThreshold()
    {
        using var git = new Git();
        using var policy = new AdoTestPolicy { Evaluations = [] };

        PullRequestEvidenceDto result = (await CreateService(git, policy).GetDetailsAsync(AdoTestApi.Origin, AdoTestApi.Identity, CancellationToken.None)).Evidence;

        Assert.Empty(result.Policies);
        Assert.Null(result.RequiredApprovals);
    }

    /// <summary>
    /// Reports a pull request without its repository or its author as an invalid response in all three
    /// queries, where it used to end in a null reference.
    /// </summary>
    [Theory]
    [InlineData("repository")]
    [InlineData("author")]
    public async Task Queries_PullRequestWithoutRequiredFacts_ReportInvalidResponse(string defect)
    {
        using var git = new Git { Defect = defect };
        IPullRequestQueryService service = CreateService(git);
        Func<Task>[] queries =
        [
            () => service.ListActiveAsync(AdoTestApi.Origin, CancellationToken.None),
            () => service.GetAsync(AdoTestApi.Origin, AdoTestApi.Identity, CancellationToken.None),
            () => service.GetDetailsAsync(AdoTestApi.Origin, AdoTestApi.Identity, CancellationToken.None)
        ];

        foreach (Func<Task> query in queries)
        {
            PullRequestAccessException failure = await Assert.ThrowsAsync<PullRequestAccessException>(query);
            Assert.Equal(PullRequestFailureKind.InvalidResponse, failure.Kind);
        }
    }

    /// <summary>
    /// Reports evidence the provider returns in a shape that cannot be read as an invalid response: a missing
    /// project, a commit without author, an empty thread, iteration, change or diff entry, and a policy
    /// evaluation without its configuration.
    /// </summary>
    [Theory]
    [InlineData("project")]
    [InlineData("commit-author")]
    [InlineData("threads")]
    [InlineData("iterations")]
    [InlineData("change")]
    [InlineData("diff")]
    [InlineData("policy")]
    public async Task Detail_MalformedEvidence_ReportsInvalidResponse(string defect)
    {
        using var git = new Git { Defect = defect };
        using var policy = new AdoTestPolicy();
        if (defect == "policy")
        {
            policy.Evaluations = [new PolicyEvaluationRecord()];
        }

        PullRequestAccessException failure = await Assert.ThrowsAsync<PullRequestAccessException>(() =>
            CreateService(git, policy).GetDetailsAsync(AdoTestApi.Origin, AdoTestApi.Identity, CancellationToken.None));

        Assert.Equal(PullRequestFailureKind.InvalidResponse, failure.Kind);
    }

    /// <summary>
    /// Stops reading changed files when the provider repeats a page instead of advancing, and reports an
    /// invalid response.
    /// </summary>
    [Fact]
    public async Task Detail_ChangePagesThatDoNotAdvance_ReportInvalidResponseInsteadOfReadingForever()
    {
        using var git = new Git { Defect = "cursor" };

        PullRequestAccessException failure = await Assert.ThrowsAsync<PullRequestAccessException>(() =>
            CreateService(git).GetDetailsAsync(AdoTestApi.Origin, AdoTestApi.Identity, CancellationToken.None));

        Assert.Equal(PullRequestFailureKind.InvalidResponse, failure.Kind);
        Assert.Equal(2, git.ChangeReads);
    }

    /// <summary>
    /// Ignores a minimum approver count that is no whole number, instead of failing the detail read.
    /// </summary>
    [Fact]
    public async Task Policies_MinimumThatIsNoNumber_ReportsNoThreshold()
    {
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
        using var git = new Git();
        using var policy = new AdoTestPolicy { Evaluations = [evaluation] };

        PullRequestEvidenceDto result = (await CreateService(git, policy).GetDetailsAsync(AdoTestApi.Origin, AdoTestApi.Identity, CancellationToken.None)).Evidence;

        Assert.Null(result.RequiredApprovals);
        Assert.Single(result.Policies);
    }

    private static IPullRequestQueryService CreateService(Git git, AdoTestPolicy? policy = null, Uri? organization = null, Uri? connectionOrganization = null) =>
        AdoConnector.Create(_ => ValueTask.FromResult<Uri?>(organization ?? new Uri("https://dev.azure.com/example")), () => "test-token",
            createConnection: (selected, token) =>
            {
                Assert.Equal(connectionOrganization ?? organization ?? new Uri("https://dev.azure.com/example"), selected);
                Assert.Equal("test-token", token);
                return new SdkConnection(git, policy);
            }).PullRequests;

    private sealed class SdkConnection(Git git, AdoTestPolicy? supplied) : IAdoConnection
    {
        private readonly AdoTestPolicy _policy = supplied ?? new();
        public Task<T> GetClientAsync<T>(CancellationToken token) where T : VssHttpClientBase
        {
            Assert.Equal(git.Signal, token);
            _policy.Signal = token;
            VssHttpClientBase client = typeof(T) == typeof(GitHttpClient) ? git
                : typeof(T) == typeof(PolicyHttpClient) ? _policy.Client
                : throw new InvalidOperationException("Unexpected SDK client.");
            return Task.FromResult((T)client);
        }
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
        internal GitPullRequestChange[] ExtraChanges { get; init; } = [];
        internal string? MissingDiffPath { get; init; }
        internal CancellationToken Signal { get; set; }
        internal int ReadCount { get; private set; }
        internal string[] SourceHeads { get; init; } = ["head"];
        internal string[] TargetHeads { get; init; } = ["target"];
        internal string IterationHead { get; init; } = "head";
        internal int?[] IterationIds { get; init; } = [1];
        private int _iterationReads;
        internal List<GitPullRequestCommentThread> Threads { get; init; } = [];
        internal LineDiffBlock[] DiffBlocks { get; init; } = [new() { ChangeType = LineDiffBlockChangeType.Add, ModifiedLinesCount = 1 }];

        /// <summary>
        /// Names the one thing this provider answers in a shape that cannot be read.
        /// </summary>
        internal string? Defect { get; init; }
        internal int ChangeReads { get; private set; }

        public override Task<List<GitPullRequest>> GetPullRequestsAsync(string project, string repositoryId, GitPullRequestSearchCriteria searchCriteria,
            int? maxCommentLength = null, int? skip = null, int? top = null, object? userState = null, CancellationToken cancellationToken = default)
        {
            Assert.Equal("Project", project);
            Assert.Equal("Repository", repositoryId);
            Assert.Equal(Signal, cancellationToken);
            Assert.Equal(PullRequestStatus.Active, searchCriteria.Status);
            Assert.Equal(100, top);
            Offsets.Add(skip!.Value);
            return Task.FromResult(Enumerable.Range(skip.Value + 1, Math.Min(100, 101 - skip.Value)).Select(Pull).ToList());
        }

        public override Task<GitPullRequest> GetPullRequestAsync(string project, string repositoryId, int pullRequestId,
            int? maxCommentLength = null, int? skip = null, int? top = null, bool? includeCommits = null,
            bool? includeWorkItemRefs = null, object? userState = null, CancellationToken cancellationToken = default)
        {
            Assert.Equal("Project", project);
            Assert.Equal("Repository", repositoryId);
            Assert.Equal(Signal, cancellationToken);
            ReadCount++;
            return Task.FromResult(Pull(pullRequestId));
        }

        public override Task<List<GitCommitRef>> GetPullRequestCommitsAsync(string project, string repositoryId, int pullRequestId,
            object? userState = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(new List<GitCommitRef>
            {
                new() { CommitId = "head", Author = Defect == "commit-author" ? null : new() { Name = "Author" }, Comment = "Change" }
            });

        public override Task<List<GitPullRequestCommentThread>> GetThreadsAsync(string project, string repositoryId, int pullRequestId,
            int? iteration = null, int? baseIteration = null, object? userState = null, CancellationToken cancellationToken = default)
        {
            Assert.Equal("Project", project);
            Assert.Equal("Repository", repositoryId);
            Assert.Equal(42, pullRequestId);
            Assert.Equal(Signal, cancellationToken);
            return Task.FromResult(Defect == "threads" ? [null!] : Threads);
        }

        public override Task<List<GitPullRequestIteration>> GetPullRequestIterationsAsync(string project, string repositoryId, int pullRequestId,
            bool? includeCommits = null, object? userState = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(Defect == "iterations" ? [null!] : new List<GitPullRequestIteration>
            {
                new() { Id = IterationIds[Math.Min(_iterationReads++, IterationIds.Length - 1)], CommonRefCommit = new() { CommitId = "base" }, SourceRefCommit = new() { CommitId = IterationHead },
                    TargetRefCommit = new() { CommitId = "target" } }
            });

        public override Task<GitPullRequestIterationChanges> GetPullRequestIterationChangesAsync(string project, string repositoryId,
            int pullRequestId, int iterationId, int? top = null, int? skip = null, int? compareTo = null, object? userState = null,
            CancellationToken cancellationToken = default)
        {
            ChangeReads++;
            Assert.InRange(ChangeReads, 1, 3);
            return Task.FromResult(new GitPullRequestIterationChanges
            {
                ChangeEntries = Enumerable.Range(1, 11).Select(number => new GitPullRequestChange
                {
                    Item = new GitItem { Path = $"/file-{number}.cs" },
                    ChangeType = VersionControlChangeType.Edit
                }).Concat(ExtraChanges).Concat(Defect == "change" ? [null!] : Array.Empty<GitPullRequestChange>()).ToArray(),
                NextTop = Defect == "cursor" ? 11 : 0,
                NextSkip = Defect == "cursor" ? 11 : 0
            });
        }

        public override Task<List<FileDiff>> GetFileDiffsAsync(FileDiffsCriteria fileDiffsCriteria, string project, string repositoryId,
            object? userState = null, CancellationToken cancellationToken = default)
        {
            Assert.Equal(Signal, cancellationToken);
            FileDiffParams[] files = fileDiffsCriteria.FileDiffParams.ToArray();
            Assert.InRange(files.Length, 1, 10);
            DiffBatches.Add(files.Length);
            DiffPaths.AddRange(files.Select(file => file.Path));
            if (files.Any(file => file.Path == MissingDiffPath))
            {
                throw new VssServiceException("VS403420: The item does not exist at the specified version.");
            }

            return Task.FromResult(Defect == "diff" ? [null!] : files.Select(file => new FileDiff
            {
                Path = file.Path,
                LineDiffBlocks = DiffBlocks
            }).ToList());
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
