using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using Epic.Connectors.GitHub;
using Epic.Connectors.GitHub.Transport;
using Epic.Modules.Workspace;
using Epic.Providers.Http;
using Epic.Reviews.Contracts.Comments;
using Epic.Reviews.Contracts.Issues;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Reviews.Contracts.Repositories;
using Epic.Testing;
using Epic.Workspace.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace Epic.Connectors.Tests;

/// <summary>
/// Answers GitHub requests from a delegate and records method, path and body of each request.
/// </summary>
internal sealed class GitHubTestApi : HttpMessageHandler
{
    internal const string MissingTokenMessage = "Configure the test token.";

    internal ConcurrentQueue<(HttpMethod Method, string Path, JsonElement Body)> Requests { get; } = new();
    internal Func<string, JsonElement, object?> Respond { get; set; } = (_, _) => throw new InvalidOperationException("Unexpected API request.");
    internal Func<CancellationToken, Task<HttpResponseMessage>>? SendResponse { get; set; }
    internal HttpStatusCode Status { get; set; } = HttpStatusCode.OK;
    internal CancellationToken Signal { get; set; }
    internal Func<string, string?>? NextPage { get; set; }

    /// <summary>
    /// Awaited with the request path after a request is recorded and before it is answered.
    /// </summary>
    internal Func<string, CancellationToken, Task>? Hold { get; set; }
    internal GitHubTestConnection Connect(Func<string?>? token = null, TimeProvider? clock = null)
    {
        var services = new ServiceCollection();
        services.AddSingleton(clock ?? TimeProvider.System);
        services.AddSingleton<IProviderCredentials>(new FixedProviderCredentials(token ?? (() => "test-secret")));
        new WorkspaceModule(NoDatabase.Path).ConfigureServices(services);
        services.UseScriptedProvider(ProviderEndpoint.GitHub, () => new BorrowedHandler(this));
        ServiceProvider provider = services.BuildServiceProvider();
        var connector = GitHubConnector.Create(provider.GetRequiredService<GitHubTransport>(),
            provider.GetRequiredService<IProviderCredentials>(), MissingTokenMessage, clock);
        return new(provider, connector);
    }

    private sealed class BorrowedHandler(GitHubTestApi api) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            api.SendAsync(request, cancellationToken);
    }

    internal static PullRequestLocatorDto Identity(int number = 42, long repository = 123) =>
        new(new("github", "https://github.com/team", repository.ToString(System.Globalization.CultureInfo.InvariantCulture)), "number:" + number);

    /// <summary>
    /// Builds a pull request response with configurable source head and fork availability.
    /// </summary>
    internal static object Pull(int number = 42, string state = "open", string? merged = null, bool deletedFork = false, string headSha = "head") => new
    {
        number,
        title = "Fix " + number,
        state,
        merged_at = merged,
        body = "Provider description",
        draft = true,
        user = new { login = "author" },
        created_at = "2026-11-01T12:00:00Z",
        closed_at = state == "closed" ? "2026-11-02T12:00:00Z" : null,
        html_url = "https://github.com/team/repo/pull/" + number,
        mergeable_state = "clean",
        commits = 1,
        changed_files = 1,
        head = new { @ref = "topic", sha = headSha, repo = deletedFork ? null : new { id = 456L, owner = new { login = "ForkOwner" } } },
        @base = new { @ref = "main", sha = "base", repo = new { id = 123L, owner = new { login = "Team" } } },
        requested_reviewers = new[] { new { login = "waiting" } },
        requested_teams = new[] { new { slug = "maintainers" } }
    };

    internal static object ReviewPage(bool second = false, bool paginate = false) => new
    {
        data = new
        {
            repository = new
            {
                pullRequest = new
                {
                    headRefOid = "head",
                    baseRefOid = "base",
                    reviewDecision = "REVIEW_REQUIRED",
                    comments = new { totalCount = 2 },
                    baseRef = new
                    {
                        branchProtectionRule = new
                        {
                            requiresApprovingReviews = true,
                            requiredApprovingReviewCount = 1,
                            requiresStatusChecks = true,
                            requiredStatusCheckContexts = new[] { "missing" }
                        }
                    },
                    reviewThreads = new
                    {
                        nodes = new[] { new { isResolved = second, comments = new { totalCount = second ? 3 : 2 } } },
                        pageInfo = new { hasNextPage = paginate && !second, endCursor = "threads-1" }
                    },
                    commits = new
                    {
                        nodes = new[] { new { commit = new { statusCheckRollup = new { contexts = new
            {
                nodes = new object[] { new { name = second ? "advisory" : "build", status = "COMPLETED", conclusion = "SUCCESS", isRequired = !second } },
                pageInfo = new { hasNextPage = paginate && !second, endCursor = "checks-1" }
            } } } } }
                    }
                }
            }
        }
    };

    internal static object Detail(string path, JsonElement body, bool paginate = false)
    {
        if (path == "/repos/team/repo/pulls/42")
        {
            return Pull();
        }

        if (path.Contains("/commits?"))
        {
            return new[] { new { sha = "commit", commit = new { author = new { name = "Author" }, message = "Reason" } } };
        }

        if (path.Contains("/files?"))
        {
            return new[] { new { filename = "new.cs", previous_filename = "old.cs", status = "renamed", additions = 4, deletions = 2, blob_url = "https://github.com/team/repo/blob/head/new.cs" } };
        }

        if (path.Contains("/reviews?"))
        {
            return new[]
        {
            new { id = 1, user = new { login = "reviewer" }, state = "APPROVED", body = "Approved", submitted_at = "2026-11-01T01:00:00Z" },
            new { id = 2, user = new { login = "reviewer" }, state = "COMMENTED", body = "", submitted_at = "2026-11-01T02:00:00Z" },
            new { id = 3, user = new { login = "changes" }, state = "CHANGES_REQUESTED", body = "", submitted_at = "2026-11-01T03:00:00Z" },
            new { id = 4, user = new { login = "dismissed" }, state = "APPROVED", body = "", submitted_at = "2026-11-01T04:00:00Z" },
            new { id = 5, user = new { login = "dismissed" }, state = "DISMISSED", body = "", submitted_at = "2026-11-01T05:00:00Z" }
        };
        }

        if (path.Contains("/rules/branches/"))
        {
            return new object[]
        {
            new { type = "pull_request", parameters = new { required_approving_review_count = 2 } },
            new { type = "required_status_checks", parameters = new { required_status_checks = new[] { new { context = "build" } } } }
        };
        }

        if (path == "/graphql")
        {
            return ReviewPage(body.GetProperty("variables").GetProperty("threads").ValueKind == JsonValueKind.String, paginate);
        }

        throw new InvalidOperationException("Unexpected API request: " + path);
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        await Assert.That(request.RequestUri!.Scheme).IsEqualTo("https");
        await Assert.That(request.RequestUri.Host).IsEqualTo("api.github.com");
        await Assert.That(request.Headers.Authorization!.Scheme).IsEqualTo("Bearer");
        await Assert.That(request.Headers.Authorization.Parameter).IsEqualTo("test-secret");
        await Assert.That(request.Headers.UserAgent).IsNotEmpty();
        await Assert.That(request.Headers.GetValues("X-GitHub-Api-Version").Single()).IsEqualTo("2026-03-10");
        await Assert.That(cancellationToken.CanBeCanceled).IsTrue();
        Signal = cancellationToken;
        JsonElement body = request.Content is null ? default : JsonDocument.Parse(await request.Content.ReadAsStringAsync(cancellationToken)).RootElement.Clone();
        var path = request.RequestUri.PathAndQuery;
        Requests.Enqueue((request.Method, path, body));
        if (Hold is not null)
        {
            await Hold(path, cancellationToken);
        }

        if (SendResponse is not null)
        {
            return await SendResponse(cancellationToken);
        }

        var result = Respond(path, body);
        if (result is HttpResponseMessage supplied)
        {
            return supplied;
        }

        var response = new HttpResponseMessage(Status) { Content = new StringContent(JsonSerializer.Serialize(result), Encoding.UTF8, "application/json") };
        if (NextPage?.Invoke(path) is { } next)
        {
            response.Headers.TryAddWithoutValidation("Link", "<" + next + ">; rel=\"next\"");
        }

        return response;
    }
}

/// <summary>
/// Owns the HTTP client and hands out the services of the connector built on it through the public entry point.
/// </summary>
internal sealed class GitHubTestConnection(ServiceProvider provider, GitHubConnector connector) : IDisposable
{
    internal IPullRequestQueryService PullRequests => connector.PullRequests;
    internal IPullRequestCommentService Comments => connector.Comments;
    internal IRepositoryService Repositories => connector.Repositories;
    internal IRepositoryIssueService Issues => connector.Issues;

    public void Dispose() => provider.Dispose();
}

/// <summary>
/// A response body that opens as its delegate says and records that it was disposed.
/// </summary>
internal sealed class ScriptedContent(Func<CancellationToken, Task<Stream>> open) : HttpContent
{
    internal bool Disposed { get; private set; }

    protected override Task<Stream> CreateContentReadStreamAsync() => open(CancellationToken.None);

    protected override Task<Stream> CreateContentReadStreamAsync(CancellationToken cancellationToken) => open(cancellationToken);

    protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
        throw new NotSupportedException("The connector reads this body as a stream.");

    protected override bool TryComputeLength(out long length)
    {
        length = 0;
        return false;
    }

    protected override void Dispose(bool disposing)
    {
        Disposed = true;
        base.Dispose(disposing);
    }
}

/// <summary>
/// A body stream that never delivers a byte and ends only when its read is cancelled.
/// </summary>
internal sealed class StalledStream : Stream
{
    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

    public override void Flush()
    {
    }

    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        return 0;
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
