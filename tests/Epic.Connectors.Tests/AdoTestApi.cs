using Epic.Connectors.Ado;
using Epic.Connectors.Ado.Comments;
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
/// Wires the Azure DevOps services to in-memory SDK clients and counts settings reads, token reads and
/// connections.
/// </summary>
internal sealed class AdoTestApi : IDisposable
{
    internal const string Origin = "https://dev.azure.com/example/Project/_git/Repository";
    internal static Guid RepositoryId { get; } = new("abcde123-1234-1234-1234-123456789abc");
    internal static Guid ProjectId { get; } = new("11111111-1111-1111-1111-111111111111");

    internal AdoTestGit Git { get; } = new();
    internal AdoTestPolicy Policies { get; } = new();
    internal List<Connection> Connections { get; } = [];
    internal Uri? ConfiguredOrganization { get; set; }
    internal string? Token { get; set; } = "test-token";
    internal Exception? ClientFailure { get; set; }
    internal TimeProvider? Clock { get; set; }
    internal CancellationToken Signal { get; set; }
    internal int SettingsReads { get; private set; }
    internal int TokenReads { get; private set; }

    internal static PullRequestLocatorDto Identity =>
        new(new("ado", "https://dev.azure.com/example", RepositoryId.ToString("D")), "number:42");

    internal IPullRequestCommentService CreateComments() => CreateConnector().Comments;

    internal IPullRequestQueryService CreateQueries() => CreateConnector().PullRequests;

    internal AdoConnector CreateConnector() =>
        FixedProviderCredentials.CreateAdo(ReadOrganization, ReadToken, clock: Clock, createConnection: CreateConnection);

    public void Dispose()
    {
        Git.Dispose();
        Policies.Dispose();
    }

    private async ValueTask<Uri?> ReadOrganization(CancellationToken cancellationToken)
    {
        await Assert.That(cancellationToken.CanBeCanceled).IsTrue();
        await Assert.That(cancellationToken.IsCancellationRequested).IsEqualTo(Signal.IsCancellationRequested);
        SettingsReads++;
        return ConfiguredOrganization;
    }

    private string? ReadToken()
    {
        TokenReads++;
        return Token;
    }

    private IAdoConnection CreateConnection(Uri organization, string token)
    {
        var connection = new Connection(this);
        Connections.Add(connection);
        Git.Signal = Signal;
        Policies.Signal = Signal;
        return connection;
    }

    /// <summary>
    /// Records which SDK clients a service asked for and whether it disposed the connection.
    /// </summary>
    internal sealed class Connection(AdoTestApi api) : IAdoConnection, IAdoPullRequestCommitPages
    {
        internal List<Type> Clients { get; } = [];
        internal bool IsDisposed { get; private set; }

        public async Task<T> GetClientAsync<T>(CancellationToken cancellationToken) where T : VssHttpClientBase
        {
            await Assert.That(IsDisposed).IsFalse();
            await Assert.That(cancellationToken.CanBeCanceled).IsTrue();
            await Assert.That(cancellationToken.IsCancellationRequested).IsEqualTo(api.Signal.IsCancellationRequested);
            cancellationToken.ThrowIfCancellationRequested();
            Clients.Add(typeof(T));
            if (api.ClientFailure is not null)
            {
                throw api.ClientFailure;
            }

            VssHttpClientBase client = typeof(T) == typeof(GitHttpClient) ? api.Git
                : typeof(T) == typeof(PolicyHttpClient) ? api.Policies.Client
                : throw new InvalidOperationException("Unexpected SDK client.");
            return (T)client;
        }

        internal List<string?> CommitContinuations { get; } = [];

        public async Task<AdoPullRequestCommitPage> ReadCommitPageAsync(string project, string repository, int pullRequest,
            string? continuationToken, CancellationToken cancellationToken)
        {
            CommitContinuations.Add(continuationToken);
            if (api.CommitTransport is { } transport)
            {
                return await transport.ReadCommitPageAsync(project, repository, pullRequest, continuationToken, cancellationToken);
            }
            return api.CommitPages is { } pages ? pages(continuationToken) : ProjectCommits(
                await api.Git.GetPullRequestCommitsAsync(project, repository, pullRequest, cancellationToken: cancellationToken));
        }

        public void Dispose() => IsDisposed = true;
    }

    internal Func<string?, AdoPullRequestCommitPage>? CommitPages { get; set; }
    internal IAdoPullRequestCommitPages? CommitTransport { get; set; }

    internal static AdoPullRequestCommitPage ProjectCommits(IReadOnlyList<GitCommitRef>? commits) =>
        new(commits?.Select(commit => new PullRequestCommitDto(commit?.CommitId!, commit?.Author?.Name!, commit?.Comment ?? string.Empty)).ToArray(), null);
}

/// <summary>
/// Hands out the in-memory SDK clients a test supplies, by their type.
/// </summary>
internal sealed class AdoTestConnection(params VssHttpClientBase[] clients) : IAdoConnection
{
    internal bool IsDisposed { get; private set; }

    public async Task<T> GetClientAsync<T>(CancellationToken cancellationToken) where T : VssHttpClientBase
    {
        await Assert.That(IsDisposed).IsFalse();
        cancellationToken.ThrowIfCancellationRequested();
        return clients.OfType<T>().Single();
    }

    public void Dispose() => IsDisposed = true;
}

/// <summary>
/// Answers Git client calls from mutable state and records every write a service dispatches.
/// </summary>
internal sealed class AdoTestGit()
    : GitHttpClient(new Uri("https://dev.azure.com/example"), new VssBasicCredential(string.Empty, "test-token"))
{
    internal CancellationToken Signal { get; set; }
    internal Exception? Failure { get; set; }
    internal Action<string>? OnCall { get; set; }
    internal string FailureAt { get; set; } = "Read";
    internal Guid ReturnedRepositoryId { get; set; } = AdoTestApi.RepositoryId;
    internal int ReturnedNumber { get; set; } = 42;
    internal string SourceHead { get; set; } = "head";

    /// <summary>
    /// Supplies a source repository for a provider response that describes a fork pull request.
    /// </summary>
    internal GitRepository? ForkRepository { get; set; }
    internal string IterationHead { get; set; } = "head";
    internal int? IterationId { get; set; } = 3;
    internal bool EmptyIterations { get; set; }
    internal Func<int?, GitPullRequestIterationChanges>? ReadChanges { get; set; }
    internal Func<GitPullRequestCommentThread, GitPullRequestCommentThread>? ThreadResponse { get; set; }
    internal Func<Comment, Comment>? ReplyResponse { get; set; }
    internal Func<Comment, Comment>? EditResponse { get; set; }
    internal List<string> Calls { get; } = [];
    internal List<GitPullRequestCommentThread> CreatedThreads { get; } = [];
    internal List<Comment> CreatedComments { get; } = [];
    internal List<(int ThreadId, int CommentId, Comment Comment)> UpdatedComments { get; } = [];
    internal List<(int ThreadId, int CommentId)> DeletedComments { get; } = [];
    internal List<(int IterationId, int? Top, int? Skip, int? BaseIterationId)> ChangeRequests { get; } = [];
    internal GitPullRequestCommentThread Thread { get; set; } = new()
    {
        Id = 10,
        Status = CommentThreadStatus.Active,
        Comments = [new Comment { Id = 7, Content = "Original", CommentType = CommentType.Text }]
    };

    public override async Task<List<GitPullRequest>> GetPullRequestsAsync(
        string project, string repositoryId, GitPullRequestSearchCriteria searchCriteria,
        int? maxCommentLength = null, int? skip = null, int? top = null, object? userState = null,
        CancellationToken cancellationToken = default)
    {
        await Record("List", project, repositoryId, cancellationToken);
        await Assert.That(searchCriteria.Status).IsEqualTo(PullRequestStatus.Active);
        await Assert.That(top).IsEqualTo(100);
        return new List<GitPullRequest> { CreatePullRequest() };
    }

    public override async Task<GitPullRequest> GetPullRequestAsync(
        string project, string repositoryId, int pullRequestId,
        int? maxCommentLength = null, int? skip = null, int? top = null, bool? includeCommits = null,
        bool? includeWorkItemRefs = null, object? userState = null, CancellationToken cancellationToken = default)
    {
        await Record("Read", project, repositoryId, cancellationToken);
        await Assert.That(pullRequestId).IsEqualTo(42);
        return CreatePullRequest();
    }

    /// <summary>
    /// Confirms the fork lookup uses its native identifier instead of a provider-returned address.
    /// </summary>
    public override async Task<GitRepository> GetRepositoryAsync(string repositoryId, object? userState = null,
        CancellationToken cancellationToken = default)
    {
        await Assert.That(repositoryId).IsEqualTo(ForkRepository?.Id.ToString("D"));
        await Record("ForkRepository", "Project", "Repository", cancellationToken);
        return ForkRepository!;
    }

    public override async Task<List<GitPullRequestIteration>> GetPullRequestIterationsAsync(
        string project, string repositoryId, int pullRequestId, bool? includeCommits = null,
        object? userState = null, CancellationToken cancellationToken = default)
    {
        await Record("Iterations", project, repositoryId, cancellationToken);
        return EmptyIterations ? new List<GitPullRequestIteration>() :
        [
            new GitPullRequestIteration
            {
                Id = IterationId,
                SourceRefCommit = new() { CommitId = IterationHead },
                CommonRefCommit = new() { CommitId = "base" },
                TargetRefCommit = new() { CommitId = "target" }
            }
        ];
    }

    public override async Task<GitPullRequestIterationChanges> GetPullRequestIterationChangesAsync(
        string project, string repositoryId, int pullRequestId, int iterationId,
        int? top = null, int? skip = null, int? compareTo = null, object? userState = null,
        CancellationToken cancellationToken = default)
    {
        await Record("Changes", project, repositoryId, cancellationToken);
        ChangeRequests.Add((iterationId, top, skip, compareTo));
        return ReadChanges is not null ? ReadChanges(skip) : new GitPullRequestIterationChanges
        {
            ChangeEntries =
            [
                new GitPullRequestChange
                {
                    ChangeTrackingId = 81,
                    ChangeType = VersionControlChangeType.Edit,
                    Item = new GitItem { Path = "/src/file.cs" }
                }
            ]
        };
    }

    public override async Task<GitPullRequestCommentThread> GetPullRequestThreadAsync(
        string project, string repositoryId, int pullRequestId, int threadId,
        int? iteration = null, int? baseIteration = null, object? userState = null,
        CancellationToken cancellationToken = default)
    {
        await Record("Thread", project, repositoryId, cancellationToken);
        await Assert.That(threadId).IsEqualTo(10);
        return Thread;
    }

    public override async Task<GitPullRequestCommentThread> CreateThreadAsync(
        GitPullRequestCommentThread commentThread, string project, string repositoryId, int pullRequestId,
        object? userState = null, CancellationToken cancellationToken = default)
    {
        CreatedThreads.Add(commentThread);
        await Record("Post", project, repositoryId, cancellationToken);
        Thread = new GitPullRequestCommentThread
        {
            Id = 10,
            Status = CommentThreadStatus.Active,
            ThreadContext = commentThread.ThreadContext,
            PullRequestThreadContext = commentThread.PullRequestThreadContext,
            Comments = [new Comment { Id = 7, Content = commentThread.Comments[0].Content, CommentType = CommentType.Text }]
        };
        return ThreadResponse is null ? Thread : ThreadResponse(Thread);
    }

    public override async Task<Comment> CreateCommentAsync(
        Comment comment, string project, string repositoryId, int pullRequestId, int threadId,
        object? userState = null, CancellationToken cancellationToken = default)
    {
        CreatedComments.Add(comment);
        await Record("Reply", project, repositoryId, cancellationToken);
        await Assert.That(threadId).IsEqualTo(10);
        var created = new Comment
        {
            Id = 8,
            ParentCommentId = comment.ParentCommentId,
            Content = comment.Content,
            CommentType = CommentType.Text
        };
        Thread.Comments.Add(created);
        return ReplyResponse is null ? created : ReplyResponse(created);
    }

    public override async Task<Comment> UpdateCommentAsync(
        Comment comment, string project, string repositoryId, int pullRequestId, int threadId, int commentId,
        object? userState = null, CancellationToken cancellationToken = default)
    {
        UpdatedComments.Add((threadId, commentId, comment));
        await Record("Edit", project, repositoryId, cancellationToken);
        var updated = new Comment { Id = checked((short)commentId), Content = comment.Content, CommentType = CommentType.Text };
        return EditResponse is null ? updated : EditResponse(updated);
    }

    public override async Task DeleteCommentAsync(
        string project, string repositoryId, int pullRequestId, int threadId, int commentId,
        object? userState = null, CancellationToken cancellationToken = default)
    {
        DeletedComments.Add((threadId, commentId));
        await Record("Delete", project, repositoryId, cancellationToken);
        Thread.Comments.Single(comment => comment.Id == commentId).IsDeleted = true;
        return;
    }

    public override async Task<List<GitCommitRef>> GetPullRequestCommitsAsync(
        string project, string repositoryId, int pullRequestId, object? userState = null,
        CancellationToken cancellationToken = default)
    {
        await Record("Commits", project, repositoryId, cancellationToken);
        return new List<GitCommitRef>
        {
            new() { CommitId = "head", Author = new() { Name = "Commit author" }, Comment = "Change" }
        };
    }

    public override async Task<List<GitPullRequestCommentThread>> GetThreadsAsync(
        string project, string repositoryId, int pullRequestId, int? iteration = null, int? baseIteration = null,
        object? userState = null, CancellationToken cancellationToken = default)
    {
        await Record("Threads", project, repositoryId, cancellationToken);
        return new List<GitPullRequestCommentThread> { Thread };
    }

    public override async Task<List<FileDiff>> GetFileDiffsAsync(
        FileDiffsCriteria fileDiffsCriteria, string project, string repositoryId,
        object? userState = null, CancellationToken cancellationToken = default)
    {
        await Record("Diffs", project, repositoryId, cancellationToken);
        return new List<FileDiff>
        {
            new()
            {
                Path = "/src/file.cs",
                LineDiffBlocks = [new LineDiffBlock { ChangeType = LineDiffBlockChangeType.Add, ModifiedLinesCount = 2 }]
            }
        };
    }

    private async Task Record(string operation, string project, string repository, CancellationToken cancellationToken)
    {
        await Assert.That(project).IsEqualTo("Project");
        await Assert.That(repository).IsEqualTo("Repository");
        await Assert.That(cancellationToken.CanBeCanceled).IsTrue();
        await Assert.That(cancellationToken.IsCancellationRequested).IsEqualTo(Signal.IsCancellationRequested);
        Calls.Add(operation);
        OnCall?.Invoke(operation);
        cancellationToken.ThrowIfCancellationRequested();
        if (operation == FailureAt && Failure is not null)
        {
            throw Failure;
        }
    }

    private GitPullRequest CreatePullRequest() => new()
    {
        PullRequestId = ReturnedNumber,
        Title = "Change",
        Description = "Provider description",
        Status = PullRequestStatus.Active,
        IsDraft = true,
        SourceRefName = "refs/heads/topic",
        TargetRefName = "refs/heads/main",
        CreatedBy = new IdentityRef { DisplayName = "Author" },
        CreationDate = DateTime.UnixEpoch,
        LastMergeSourceCommit = new() { CommitId = SourceHead },
        ForkSource = ForkRepository is { } fork ? new() { Repository = new() { Id = fork.Id } } : null,
        LastMergeTargetCommit = new() { CommitId = "target" },
        Repository = new GitRepository { Id = ReturnedRepositoryId, ProjectReference = new() { Id = AdoTestApi.ProjectId } },
        Reviewers = [new IdentityRefWithVote { DisplayName = "Reviewer", Vote = 10, IsRequired = true }]
    };
}

/// <summary>
/// Returns one approved blocking policy, or the configured failure.
/// </summary>
internal sealed class AdoTestPolicy : IDisposable
{
    internal AdoTestPolicy() => Client = new ClientCore(this);
    internal PolicyHttpClient Client { get; }
    internal CancellationToken Signal { get; set; }
    internal Exception? Failure { get; set; }
    internal int Reads { get; private set; }
    internal List<PolicyEvaluationRecord> Evaluations { get; set; } =
    [
        new()
        {
            Configuration = new()
            {
                Type = new() { Id = new("fa4e907d-c16b-4a4c-9dfa-4906e5d171dd"), DisplayName = "Minimum reviewers" },
                IsBlocking = true,
                Settings = new JObject { ["minimumApproverCount"] = 2 }
            },
            Status = PolicyEvaluationStatus.Approved
        }
    ];

    public void Dispose() => Client.Dispose();

    private sealed class ClientCore(AdoTestPolicy owner)
        : PolicyHttpClient(new Uri("https://dev.azure.com/example/"), new Response(owner), disposeHandler: true)
    {
        protected override async Task<HttpRequestMessage> CreateRequestMessageAsync(HttpMethod method,
            IEnumerable<KeyValuePair<string, string>>? additionalHeaders, Guid locationId, object? routeValues,
            ApiResourceVersion version, HttpContent? content, IEnumerable<KeyValuePair<string, string>>? queryParameters,
            object? userState, CancellationToken cancellationToken, string? mediaType)
        {
            await Assert.That(method).IsEqualTo(HttpMethod.Get);
            await Assert.That(locationId).IsNotEqualTo(Guid.Empty);
            await Assert.That(routeValues).IsNotNull();
            await Assert.That(cancellationToken.CanBeCanceled).IsTrue();
            await Assert.That(cancellationToken.IsCancellationRequested).IsEqualTo(owner.Signal.IsCancellationRequested);
            cancellationToken.ThrowIfCancellationRequested();
            owner.Reads++;
            if (owner.Failure is not null)
            {
                throw owner.Failure;
            }

            var locations = new ApiResourceLocationCollection();
            locations.AddResourceLocation(new ApiResourceLocation
            {
                Id = locationId,
                Area = "policy",
                ResourceName = "evaluations",
                RouteTemplate = "{project}/_apis/policy/evaluations",
                MinVersion = new Version(1, 0),
                MaxVersion = new Version(7, 2),
                ReleasedVersion = new Version(7, 1),
                ResourceVersion = 1
            });
            SetResourceLocations(locations);
            return await base.CreateRequestMessageAsync(method, additionalHeaders, locationId, routeValues, version,
                content, queryParameters, userState, cancellationToken, mediaType);
        }
    }

    private sealed class Response(AdoTestPolicy owner) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(request);
            await Assert.That(request.Method).IsEqualTo(HttpMethod.Get);
            await Assert.That(request.RequestUri!.Host).IsEqualTo("dev.azure.com");
            await Assert.That(request.RequestUri.AbsolutePath).IsEqualTo($"/example/{AdoTestApi.ProjectId}/_apis/policy/evaluations");
            await Assert.That(Uri.UnescapeDataString(request.RequestUri.Query)).Contains($"artifactId=vstfs:///CodeReview/CodeReviewId/{AdoTestApi.ProjectId}/42", StringComparison.Ordinal);
            return new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                RequestMessage = request,
                Content = new StringContent(Newtonsoft.Json.JsonConvert.SerializeObject(new
                {
                    count = owner.Evaluations.Count,
                    value = owner.Evaluations
                }), System.Text.Encoding.UTF8, "application/json")
            };
        }
    }
}
