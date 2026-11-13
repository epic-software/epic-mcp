using Epic.Connectors.Ado;
using Epic.Connectors.Ado.PullRequests;
using Epic.Reviews.Contracts.PullRequests;
using Microsoft.TeamFoundation.Policy.WebApi;
using Microsoft.TeamFoundation.SourceControl.WebApi;
using Microsoft.VisualStudio.Services.Common;
using Microsoft.VisualStudio.Services.WebApi;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Epic.UnitTests;

[Trait("Requirement", "labs-workspace-pull-requests")]
public sealed class AdoPullRequestTests
{
    [Theory]
    [InlineData("https://user@dev.azure.com/organization/My%20Project/_git/Repo%20Name", "https://dev.azure.com/organization", "My Project", "Repo Name")]
    [InlineData("git@ssh.dev.azure.com:v3/organization/Project/Repository", "https://dev.azure.com/organization", "Project", "Repository")]
    [InlineData("ssh://git@ssh.dev.azure.com/v3/organization/Project/Repository", "https://dev.azure.com/organization", "Project", "Repository")]
    [InlineData("https://organization.visualstudio.com/Project/_git/Repository", "https://organization.visualstudio.com/", "Project", "Repository")]
    public void Origin_ResolvesProviderAddressWithoutCheckoutLabels(string remote, string organization, string project, string repository)
    {
        AdoRepositoryAddress address = AdoRepositoryAddress.Parse(remote)!;
        Assert.Equal(new Uri(organization), address.OrganizationUrl);
        Assert.Equal(project, address.Project);
        Assert.Equal(repository, address.Repository);
    }

    [Theory]
    [InlineData("https://github.com/organization/repository")]
    [InlineData("https://dev.azure.com/organization/project/repository")]
    [InlineData("https://dev.azure.com.evil.test/organization/project/_git/repository")]
    [InlineData("C:/repository")]
    public void Origin_RejectsNonAzureOrigins(string remote) => Assert.Null(AdoRepositoryAddress.Parse(remote));

    [Theory]
    [InlineData("https://dev.azure.com/ORGANIZATION/Project/_git/Repository")]
    [InlineData("https://organization.visualstudio.com/Project/_git/Repository")]
    [InlineData("git@ssh.dev.azure.com:v3/organization/Project/Repository")]
    public void Preview_KeepsProviderTextAndCanonicalIdentityAcrossOriginAliases(string remote)
    {
        var pull = new PullRequestInfo(42, "Change", "Active", "Succeeded", "Author", "topic", "main", "Provider description", [])
        {
            RepositoryId = Guid.NewGuid(),
            SourceRepositoryId = Guid.NewGuid()
        };
        AdoRepositoryAddress canonical = AdoRepositoryAddress.Parse("https://dev.azure.com/organization/Project/_git/Repository")!;
        AdoRepositoryAddress alias = AdoRepositoryAddress.Parse(remote)!;

        PullRequestSnapshotDto expected = AdoPullRequestMapping.CreatePreview(canonical, pull, DateTimeOffset.UnixEpoch).Observation;
        PullRequestPreviewDto preview = AdoPullRequestMapping.CreatePreview(alias, pull, DateTimeOffset.UnixEpoch);
        PullRequestSnapshotDto actual = preview.Observation;

        Assert.Equal("Provider description", preview.Description);
        Assert.Equal("Author", actual.CreatedBy);
        Assert.Equal(expected.Identity, actual.Identity);
        Assert.Equal(expected.SourceRepository, actual.SourceRepository);
        Assert.Equal("https://dev.azure.com/organization", actual.TargetRepository.Organization);
        Assert.Equal(alias.OrganizationUrl.AbsoluteUri.TrimEnd('/') + "/Project/_git/Repository/pullrequest/42",
            actual.WebUrl!.AbsoluteUri);
    }

    [Fact]
    public async Task List_RequestsActivePagesAndKeepsProviderIdentityDraftAndDates()
    {
        using var git = new Git();
        var service = new PullRequestService(git, new PolicyReader(false));
        using var cancellation = new CancellationTokenSource();
        git.Signal = cancellation.Token;
        IReadOnlyList<PullRequestInfo> pulls = await service.ListAsync("Project", "Repository", cancellation.Token);
        Assert.Equal(new[] { 0, 100 }, git.Offsets);
        Assert.Equal(101, pulls.Count);
        Assert.Equal(101, pulls[0].Number);
        Assert.Equal(git.RepositoryId, pulls[0].RepositoryId);
        Assert.Equal(git.RepositoryId, pulls[0].SourceRepositoryId);
        Assert.True(pulls[0].IsDraft);
        Assert.Equal("fix", pulls[0].SourceBranch);
        Assert.Equal(TimeSpan.Zero, pulls[0].CreatedAtUtc.Offset);
        Assert.Null(pulls[0].ClosedAtUtc);
    }

    [Fact]
    public async Task Read_RequestsOnlyTheSelectedMetadataAndPassesCancellation()
    {
        using var git = new Git();
        var service = new PullRequestService(git, new PolicyReader(false));
        using var cancellation = new CancellationTokenSource();
        git.Signal = cancellation.Token;
        Assert.Equal(42, (await service.ReadAsync("Project", "Repository", 42, cancellation.Token)).Number);
        Assert.Empty(git.Offsets);
        Assert.Equal(1, git.ReadCount);
    }

    [Fact]
    public void TextDiff_CountsEditsOnceAndKeepsExtraLinesAndUnchangedContextSeparate()
    {
        PullRequestChange change = PullRequestService.WithCounts(new("/file.cs", "Edit"),
        [
            new() { ChangeType = LineDiffBlockChangeType.None, OriginalLinesCount = 100, ModifiedLinesCount = 100 },
            new() { ChangeType = LineDiffBlockChangeType.Add, ModifiedLinesCount = 4 },
            new() { ChangeType = LineDiffBlockChangeType.Delete, OriginalLinesCount = 3 },
            new() { ChangeType = LineDiffBlockChangeType.Edit, OriginalLinesCount = 2, ModifiedLinesCount = 5 },
            new() { ChangeType = LineDiffBlockChangeType.Edit, OriginalLinesCount = 6, ModifiedLinesCount = 4 }
        ]);
        Assert.Equal(7, change.AddedLines);
        Assert.Equal(6, change.ModifiedLines);
        Assert.Equal(5, change.RemovedLines);
        Assert.Equal("/file.cs", change.Path);
    }

    [Fact]
    public async Task Detail_BatchesFileDiffsWithinTheAzureDevOpsLimit()
    {
        using var git = new Git();
        using var cancellation = new CancellationTokenSource();
        git.Signal = cancellation.Token;
        IReadOnlyList<PullRequestChange> changes = await new PullRequestService(git, new PolicyReader(false)).ChangesAsync("Project", "Repository", 42, cancellation.Token);

        Assert.Equal(new[] { 10, 1 }, git.DiffBatches);
        Assert.Equal(11, changes.Count);
        Assert.Equal("/file-11.cs", changes[^1].Path);
    }

    [Fact]
    public async Task Detail_KeepsFilesWhenAzureDevOpsRejectsOneDiff()
    {
        using var git = new Git { MissingDiffPath = "/file-2.cs" };
        IReadOnlyList<PullRequestChange> changes = await new PullRequestService(git, new PolicyReader(false)).ChangesAsync("Project", "Repository", 42, CancellationToken.None);

        Assert.Equal(11, changes.Count);
        Assert.Null(changes[1].AddedLines);
        Assert.All(changes.Where(change => change.Path != git.MissingDiffPath), change => Assert.Equal(1, change.AddedLines));
        Assert.Equal(new[] { 10 }.Concat(Enumerable.Repeat(1, 11)), git.DiffBatches);
    }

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

        IReadOnlyList<PullRequestChange> changes = await new PullRequestService(git, new PolicyReader(false)).ChangesAsync("Project", "Repository", 42, CancellationToken.None);

        Assert.Equal(12, changes.Count);
        PullRequestChange deleted = Assert.Single(changes, change => change.ChangeType == "Delete");
        Assert.Equal("/deleted.cs", deleted.Path);
        Assert.Contains("/deleted.cs", git.DiffPaths);
    }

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

        PullRequestThreads counts = await new PullRequestService(git, new PolicyReader(false)).ThreadsAsync("Project", "Repository", 42, cancellation.Token);

        Assert.Equal(1, counts.Active);
        Assert.Equal(1, counts.Resolved);
        Assert.Equal(4, counts.CommentCount);
    }

    [Fact]
    public async Task Detail_ReportsZeroCommentsForAnEmptyPullRequest()
    {
        using var git = new Git();

        PullRequestThreads counts = await new PullRequestService(git, new PolicyReader(false)).ThreadsAsync("Project", "Repository", 42, CancellationToken.None);

        Assert.Equal(0, counts.CommentCount);
    }

    [Fact]
    public async Task Detail_ReturnsEvidenceOnlyWhenSummaryAndIterationRemainOnTheSameCommits()
    {
        using var git = new Git();
        var service = new PullRequestService(git, new PolicyReader(true));
        PullRequestDetail result = await service.GetAsync("Project", "Repository", 42, CancellationToken.None);
        Assert.Equal(2, git.ReadCount);
        Assert.Equal("head", Assert.Single(result.Commits).Id);
        Assert.Equal(11, result.Changes.Count);
    }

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
        var service = new PullRequestService(git, new PolicyReader(true));
        PullRequestAccessException failure = await Assert.ThrowsAsync<PullRequestAccessException>(() =>
            service.GetAsync("Project", "Repository", 42, CancellationToken.None));
        Assert.Contains("Retry the read", failure.Message);
    }

    [Fact]
    public async Task Detail_AStableAdvancedTargetDoesNotInvalidateTheHistoricalIterationTarget()
    {
        using var git = new Git { TargetHeads = ["advanced"] };
        var service = new PullRequestService(git, new PolicyReader(true));

        PullRequestDetail result = await service.GetAsync("Project", "Repository", 42, CancellationToken.None);

        Assert.Equal(11, result.Changes.Count);
        Assert.Equal(2, git.ReadCount);
    }

    [Fact]
    public void Policies_UsesTheStrictestBlockingMinimumAndPreservesOtherPolicyEvidence()
    {
        Guid minimum = Guid.Parse("fa4e907d-c16b-4a4c-9dfa-4906e5d171dd");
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
        PullRequestPolicies result = AdoPullRequestPolicyReader.Project([
            Evaluation(minimum, true, 2), Evaluation(minimum, true, 3),
            Evaluation(minimum, false, 9), Evaluation(Guid.NewGuid(), true, 8)]);

        Assert.Equal(3, result.RequiredApprovals);
        Assert.Equal(4, result.Items.Count);
        Assert.All(result.Items, policy => Assert.Equal("Approved", policy.Status));
        Assert.Null(AdoPullRequestPolicyReader.Project([]).RequiredApprovals);
    }

    private sealed class PolicyReader(bool expected) : IPullRequestPolicyReader
    {
        public Task<PullRequestPolicies> ReadAsync(Guid projectId, int pullRequestNumber, CancellationToken cancellationToken)
        {
            Assert.True(expected, "Metadata and file diffs must use only the Git client.");
            Assert.Equal(Guid.Parse("11111111-1111-1111-1111-111111111111"), projectId);
            Assert.Equal(42, pullRequestNumber);
            return Task.FromResult(new PullRequestPolicies([], null));
        }
    }

    private sealed class Git() : GitHttpClient(new Uri("https://dev.azure.com/example"), new VssBasicCredential("", "test"))
    {
        internal Guid RepositoryId { get; } = Guid.NewGuid();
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
                new() { CommitId = "head", Author = new() { Name = "Author" }, Comment = "Change" }
            });

        public override Task<List<GitPullRequestCommentThread>> GetThreadsAsync(string project, string repositoryId, int pullRequestId,
            int? iteration = null, int? baseIteration = null, object? userState = null, CancellationToken cancellationToken = default)
        {
            Assert.Equal("Project", project);
            Assert.Equal("Repository", repositoryId);
            Assert.Equal(42, pullRequestId);
            Assert.Equal(Signal, cancellationToken);
            return Task.FromResult(Threads);
        }

        public override Task<List<GitPullRequestIteration>> GetPullRequestIterationsAsync(string project, string repositoryId, int pullRequestId,
            bool? includeCommits = null, object? userState = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(new List<GitPullRequestIteration>
            {
                new() { Id = IterationIds[Math.Min(_iterationReads++, IterationIds.Length - 1)], CommonRefCommit = new() { CommitId = "base" }, SourceRefCommit = new() { CommitId = IterationHead },
                    TargetRefCommit = new() { CommitId = "target" } }
            });

        public override Task<GitPullRequestIterationChanges> GetPullRequestIterationChangesAsync(string project, string repositoryId,
            int pullRequestId, int iterationId, int? top = null, int? skip = null, int? compareTo = null, object? userState = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new GitPullRequestIterationChanges
            {
                ChangeEntries = Enumerable.Range(1, 11).Select(number => new GitPullRequestChange
                {
                    Item = new GitItem { Path = $"/file-{number}.cs" },
                    ChangeType = VersionControlChangeType.Edit
                }).Concat(ExtraChanges).ToArray()
            });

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

            return Task.FromResult(files.Select(file => new FileDiff
            {
                Path = file.Path,
                LineDiffBlocks = [new LineDiffBlock { ChangeType = LineDiffBlockChangeType.Add, ModifiedLinesCount = 1 }]
            }).ToList());
        }

        private GitPullRequest Pull(int number) => new()
        {
            PullRequestId = number,
            Title = "Fix " + number,
            Status = PullRequestStatus.Active,
            IsDraft = true,
            CreatedBy = new IdentityRef { DisplayName = "Author" },
            CreationDate = new DateTime(2026, 11, 5, 10, 0, 0, DateTimeKind.Utc),
            SourceRefName = "refs/heads/fix",
            TargetRefName = "refs/heads/main",
            LastMergeSourceCommit = new() { CommitId = SourceHeads[Math.Clamp(ReadCount - 1, 0, SourceHeads.Length - 1)] },
            LastMergeTargetCommit = new() { CommitId = TargetHeads[Math.Clamp(ReadCount - 1, 0, TargetHeads.Length - 1)] },
            Repository = new GitRepository { Id = RepositoryId, ProjectReference = new() { Id = Guid.Parse("11111111-1111-1111-1111-111111111111") } }
        };
    }
}
