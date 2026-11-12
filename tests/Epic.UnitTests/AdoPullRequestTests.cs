using Epic.Connectors.Ado;
using Epic.Connectors.Ado.PullRequests;
using Microsoft.TeamFoundation.Policy.WebApi;
using Microsoft.TeamFoundation.SourceControl.WebApi;
using Microsoft.VisualStudio.Services.Common;
using Microsoft.VisualStudio.Services.WebApi;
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
        var address = AdoRepositoryAddress.Parse(remote)!;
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
        var canonical = AdoRepositoryAddress.Parse("https://dev.azure.com/organization/Project/_git/Repository")!;
        var alias = AdoRepositoryAddress.Parse(remote)!;

        var expected = AdoPullRequestQueryService.Preview(canonical, pull, DateTimeOffset.UnixEpoch).Observation;
        var preview = AdoPullRequestQueryService.Preview(alias, pull, DateTimeOffset.UnixEpoch);
        var actual = preview.Observation;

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
        var service = new PullRequestService(git, UnexpectedPolicyClient);
        using var cancellation = new CancellationTokenSource();
        git.Signal = cancellation.Token;
        var pulls = await service.ListAsync("Project", "Repository", cancellation.Token);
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
        var service = new PullRequestService(git, UnexpectedPolicyClient);
        using var cancellation = new CancellationTokenSource();
        git.Signal = cancellation.Token;
        Assert.Equal(42, (await service.ReadAsync("Project", "Repository", 42, cancellation.Token)).Number);
        Assert.Empty(git.Offsets);
        Assert.Equal(1, git.ReadCount);
    }

    [Fact]
    public void TextDiff_CountsEditsOnceAndKeepsExtraLinesAndUnchangedContextSeparate()
    {
        var change = PullRequestService.WithCounts(new("/file.cs", "Edit"),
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
        var changes = await new PullRequestService(git, UnexpectedPolicyClient).ChangesAsync("Project", "Repository", 42, cancellation.Token);

        Assert.Equal(new[] { 10, 1 }, git.DiffBatches);
        Assert.Equal(11, changes.Count);
        Assert.Equal("/file-11.cs", changes[^1].Path);
    }

    [Fact]
    public async Task Detail_KeepsFilesWhenAzureDevOpsRejectsOneDiff()
    {
        using var git = new Git { MissingDiffPath = "/file-2.cs" };
        var changes = await new PullRequestService(git, UnexpectedPolicyClient).ChangesAsync("Project", "Repository", 42, CancellationToken.None);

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

        var changes = await new PullRequestService(git, UnexpectedPolicyClient).ChangesAsync("Project", "Repository", 42, CancellationToken.None);

        Assert.Equal(12, changes.Count);
        var deleted = Assert.Single(changes, change => change.ChangeType == "Delete");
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
                new() { Status = CommentThreadStatus.Active }
            ]
        };

        var counts = await new PullRequestService(git, UnexpectedPolicyClient).ThreadsAsync("Project", "Repository", 42, cancellation.Token);

        Assert.Equal(1, counts.Active);
        Assert.Equal(1, counts.Resolved);
        Assert.Equal(4, counts.CommentCount);
    }

    [Fact]
    public async Task Detail_ReportsZeroCommentsForAnEmptyPullRequest()
    {
        using var git = new Git();

        var counts = await new PullRequestService(git, UnexpectedPolicyClient).ThreadsAsync("Project", "Repository", 42, CancellationToken.None);

        Assert.Equal(0, counts.CommentCount);
    }

    private static Task<PolicyHttpClient> UnexpectedPolicyClient(CancellationToken cancellationToken) =>
        throw new InvalidOperationException("Metadata and file diffs must use only the Git client.");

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
                new() { Id = 1, CommonRefCommit = new() { CommitId = "base" }, SourceRefCommit = new() { CommitId = "head" } }
            });

        public override Task<GitPullRequestIterationChanges> GetPullRequestIterationChangesAsync(string project, string repositoryId,
            int pullRequestId, int iterationId, int? top = null, int? skip = null, int? compareTo = null, object? userState = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new GitPullRequestIterationChanges
            {
                ChangeEntries = Enumerable.Range(1, 11).Select(number => new GitPullRequestChange
                {
                    Item = new GitItem { Path = $"/file-{number}.cs" }, ChangeType = VersionControlChangeType.Edit
                }).Concat(ExtraChanges).ToArray()
            });

        public override Task<List<FileDiff>> GetFileDiffsAsync(FileDiffsCriteria fileDiffsCriteria, string project, string repositoryId,
            object? userState = null, CancellationToken cancellationToken = default)
        {
            Assert.Equal(Signal, cancellationToken);
            var files = fileDiffsCriteria.FileDiffParams.ToArray();
            Assert.InRange(files.Length, 1, 10);
            DiffBatches.Add(files.Length);
            DiffPaths.AddRange(files.Select(file => file.Path));
            if (files.Any(file => file.Path == MissingDiffPath))
                throw new VssServiceException("VS403420: The item does not exist at the specified version.");
            return Task.FromResult(files.Select(file => new FileDiff
            {
                Path = file.Path,
                LineDiffBlocks = [new LineDiffBlock { ChangeType = LineDiffBlockChangeType.Add, ModifiedLinesCount = 1 }]
            }).ToList());
        }

        private GitPullRequest Pull(int number) => new()
        {
            PullRequestId = number, Title = "Fix " + number, Status = PullRequestStatus.Active, IsDraft = true,
            CreatedBy = new IdentityRef { DisplayName = "Author" }, CreationDate = new DateTime(2026, 11, 5, 10, 0, 0, DateTimeKind.Utc),
            SourceRefName = "refs/heads/fix", TargetRefName = "refs/heads/main", Repository = new GitRepository { Id = RepositoryId }
        };
    }
}
