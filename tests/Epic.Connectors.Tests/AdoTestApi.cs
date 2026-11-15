using Epic.Connectors.Ado;
using Epic.Connectors.Ado.Comments;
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
    internal TimeProvider? Clock { get; init; }
    internal CancellationToken Signal { get; set; }
    internal int SettingsReads { get; private set; }
    internal int TokenReads { get; private set; }

    internal static PullRequestLocatorDto Identity =>
        new(new("ado", "https://dev.azure.com/example", RepositoryId.ToString("D")), "number:42");

    internal IPullRequestCommentService CreateComments() => CreateConnector().Comments;

    internal IPullRequestQueryService CreateQueries() => CreateConnector().PullRequests;

    internal AdoConnector CreateConnector() =>
        AdoConnector.Create(ReadOrganization, ReadToken, clock: Clock, createConnection: CreateConnection);

    public void Dispose()
    {
        Git.Dispose();
        Policies.Dispose();
    }

    private ValueTask<Uri?> ReadOrganization(CancellationToken cancellationToken)
    {
        Assert.Equal(Signal, cancellationToken);
        SettingsReads++;
        return ValueTask.FromResult(ConfiguredOrganization);
    }

    private string? ReadToken()
    {
        TokenReads++;
        return Token;
    }

    private IAdoConnection CreateConnection(Uri organization, string token)
    {
        Assert.Equal(new Uri("https://dev.azure.com/example"), organization);
        Assert.Equal(Token, token);
        var connection = new Connection(this);
        Connections.Add(connection);
        Git.Signal = Signal;
        Policies.Signal = Signal;
        return connection;
    }

    /// <summary>
    /// Records which SDK clients a service asked for and whether it disposed the connection.
    /// </summary>
    internal sealed class Connection(AdoTestApi api) : IAdoConnection
    {
        internal List<Type> Clients { get; } = [];
        internal bool IsDisposed { get; private set; }

        public Task<T> GetClientAsync<T>(CancellationToken cancellationToken) where T : VssHttpClientBase
        {
            Assert.False(IsDisposed);
            Assert.Equal(api.Signal, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            Clients.Add(typeof(T));
            if (api.ClientFailure is not null)
            {
                return Task.FromException<T>(api.ClientFailure);
            }

            VssHttpClientBase client = typeof(T) == typeof(GitHttpClient) ? api.Git
                : typeof(T) == typeof(PolicyHttpClient) ? api.Policies.Client
                : throw new InvalidOperationException("Unexpected SDK client.");
            return Task.FromResult((T)client);
        }

        public void Dispose() => IsDisposed = true;
    }
}

/// <summary>
/// Hands out the in-memory SDK clients a test supplies, by their type.
/// </summary>
internal sealed class AdoTestConnection(params VssHttpClientBase[] clients) : IAdoConnection
{
    internal bool IsDisposed { get; private set; }

    public Task<T> GetClientAsync<T>(CancellationToken cancellationToken) where T : VssHttpClientBase
    {
        Assert.False(IsDisposed);
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(clients.OfType<T>().Single());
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

    public override Task<List<GitPullRequest>> GetPullRequestsAsync(
        string project, string repositoryId, GitPullRequestSearchCriteria searchCriteria,
        int? maxCommentLength = null, int? skip = null, int? top = null, object? userState = null,
        CancellationToken cancellationToken = default)
    {
        Record("List", project, repositoryId, cancellationToken);
        Assert.Equal(PullRequestStatus.Active, searchCriteria.Status);
        Assert.Equal(100, top);
        return Task.FromResult(new List<GitPullRequest> { CreatePullRequest() });
    }

    public override Task<GitPullRequest> GetPullRequestAsync(
        string project, string repositoryId, int pullRequestId,
        int? maxCommentLength = null, int? skip = null, int? top = null, bool? includeCommits = null,
        bool? includeWorkItemRefs = null, object? userState = null, CancellationToken cancellationToken = default)
    {
        Record("Read", project, repositoryId, cancellationToken);
        Assert.Equal(42, pullRequestId);
        return Task.FromResult(CreatePullRequest());
    }

    public override Task<List<GitPullRequestIteration>> GetPullRequestIterationsAsync(
        string project, string repositoryId, int pullRequestId, bool? includeCommits = null,
        object? userState = null, CancellationToken cancellationToken = default)
    {
        Record("Iterations", project, repositoryId, cancellationToken);
        return Task.FromResult(EmptyIterations ? new List<GitPullRequestIteration>() :
        [
            new GitPullRequestIteration
            {
                Id = IterationId,
                SourceRefCommit = new() { CommitId = IterationHead },
                CommonRefCommit = new() { CommitId = "base" },
                TargetRefCommit = new() { CommitId = "target" }
            }
        ]);
    }

    public override Task<GitPullRequestIterationChanges> GetPullRequestIterationChangesAsync(
        string project, string repositoryId, int pullRequestId, int iterationId,
        int? top = null, int? skip = null, int? compareTo = null, object? userState = null,
        CancellationToken cancellationToken = default)
    {
        Record("Changes", project, repositoryId, cancellationToken);
        ChangeRequests.Add((iterationId, top, skip, compareTo));
        return Task.FromResult(ReadChanges is not null ? ReadChanges(skip) : new GitPullRequestIterationChanges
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
        });
    }

    public override Task<GitPullRequestCommentThread> GetPullRequestThreadAsync(
        string project, string repositoryId, int pullRequestId, int threadId,
        int? iteration = null, int? baseIteration = null, object? userState = null,
        CancellationToken cancellationToken = default)
    {
        Record("Thread", project, repositoryId, cancellationToken);
        Assert.Equal(10, threadId);
        return Task.FromResult(Thread);
    }

    public override Task<GitPullRequestCommentThread> CreateThreadAsync(
        GitPullRequestCommentThread commentThread, string project, string repositoryId, int pullRequestId,
        object? userState = null, CancellationToken cancellationToken = default)
    {
        CreatedThreads.Add(commentThread);
        Record("Post", project, repositoryId, cancellationToken);
        Thread = new GitPullRequestCommentThread
        {
            Id = 10,
            Status = CommentThreadStatus.Active,
            ThreadContext = commentThread.ThreadContext,
            PullRequestThreadContext = commentThread.PullRequestThreadContext,
            Comments = [new Comment { Id = 7, Content = commentThread.Comments[0].Content, CommentType = CommentType.Text }]
        };
        return Task.FromResult(ThreadResponse is null ? Thread : ThreadResponse(Thread));
    }

    public override Task<Comment> CreateCommentAsync(
        Comment comment, string project, string repositoryId, int pullRequestId, int threadId,
        object? userState = null, CancellationToken cancellationToken = default)
    {
        CreatedComments.Add(comment);
        Record("Reply", project, repositoryId, cancellationToken);
        Assert.Equal(10, threadId);
        var created = new Comment
        {
            Id = 8,
            ParentCommentId = comment.ParentCommentId,
            Content = comment.Content,
            CommentType = CommentType.Text
        };
        Thread.Comments.Add(created);
        return Task.FromResult(ReplyResponse is null ? created : ReplyResponse(created));
    }

    public override Task<Comment> UpdateCommentAsync(
        Comment comment, string project, string repositoryId, int pullRequestId, int threadId, int commentId,
        object? userState = null, CancellationToken cancellationToken = default)
    {
        UpdatedComments.Add((threadId, commentId, comment));
        Record("Edit", project, repositoryId, cancellationToken);
        var updated = new Comment { Id = checked((short)commentId), Content = comment.Content, CommentType = CommentType.Text };
        return Task.FromResult(EditResponse is null ? updated : EditResponse(updated));
    }

    public override Task DeleteCommentAsync(
        string project, string repositoryId, int pullRequestId, int threadId, int commentId,
        object? userState = null, CancellationToken cancellationToken = default)
    {
        DeletedComments.Add((threadId, commentId));
        Record("Delete", project, repositoryId, cancellationToken);
        Thread.Comments.Single(comment => comment.Id == commentId).IsDeleted = true;
        return Task.CompletedTask;
    }

    public override Task<List<GitCommitRef>> GetPullRequestCommitsAsync(
        string project, string repositoryId, int pullRequestId, object? userState = null,
        CancellationToken cancellationToken = default)
    {
        Record("Commits", project, repositoryId, cancellationToken);
        return Task.FromResult(new List<GitCommitRef>
        {
            new() { CommitId = "head", Author = new() { Name = "Commit author" }, Comment = "Change" }
        });
    }

    public override Task<List<GitPullRequestCommentThread>> GetThreadsAsync(
        string project, string repositoryId, int pullRequestId, int? iteration = null, int? baseIteration = null,
        object? userState = null, CancellationToken cancellationToken = default)
    {
        Record("Threads", project, repositoryId, cancellationToken);
        return Task.FromResult(new List<GitPullRequestCommentThread> { Thread });
    }

    public override Task<List<FileDiff>> GetFileDiffsAsync(
        FileDiffsCriteria fileDiffsCriteria, string project, string repositoryId,
        object? userState = null, CancellationToken cancellationToken = default)
    {
        Record("Diffs", project, repositoryId, cancellationToken);
        return Task.FromResult(new List<FileDiff>
        {
            new()
            {
                Path = "/src/file.cs",
                LineDiffBlocks = [new LineDiffBlock { ChangeType = LineDiffBlockChangeType.Add, ModifiedLinesCount = 2 }]
            }
        });
    }

    private void Record(string operation, string project, string repository, CancellationToken cancellationToken)
    {
        Assert.Equal("Project", project);
        Assert.Equal("Repository", repository);
        Assert.Equal(Signal, cancellationToken);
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
        protected override Task<HttpRequestMessage> CreateRequestMessageAsync(HttpMethod method,
            IEnumerable<KeyValuePair<string, string>>? additionalHeaders, Guid locationId, object? routeValues,
            ApiResourceVersion version, HttpContent? content, IEnumerable<KeyValuePair<string, string>>? queryParameters,
            object? userState, CancellationToken cancellationToken, string? mediaType)
        {
            Assert.Equal(HttpMethod.Get, method);
            Assert.NotEqual(Guid.Empty, locationId);
            Assert.NotNull(routeValues);
            Assert.Equal(owner.Signal, cancellationToken);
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
            return base.CreateRequestMessageAsync(method, additionalHeaders, locationId, routeValues, version,
                content, queryParameters, userState, cancellationToken, mediaType);
        }
    }

    private sealed class Response(AdoTestPolicy owner) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(request);
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal("dev.azure.com", request.RequestUri!.Host);
            Assert.Equal($"/example/{AdoTestApi.ProjectId}/_apis/policy/evaluations", request.RequestUri.AbsolutePath);
            Assert.Contains($"artifactId=vstfs:///CodeReview/CodeReviewId/{AdoTestApi.ProjectId}/42",
                Uri.UnescapeDataString(request.RequestUri.Query), StringComparison.Ordinal);
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                RequestMessage = request,
                Content = new StringContent(Newtonsoft.Json.JsonConvert.SerializeObject(new
                {
                    count = owner.Evaluations.Count,
                    value = owner.Evaluations
                }), System.Text.Encoding.UTF8, "application/json")
            });
        }
    }
}
