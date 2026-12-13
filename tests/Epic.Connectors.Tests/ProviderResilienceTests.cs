using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using Epic.Connectors.Ado.Transport;
using Epic.Connectors.GitHub;
using Epic.Connectors.GitHub.Transport;
using Epic.Modules.Workspace;
using Epic.Providers.Http;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Reviews.Contracts.Repositories;
using Epic.Testing;
using Epic.Workspace.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace Epic.Connectors.Tests;

/// <summary>
/// Exercises the actual host pipelines with a scripted HTTP endpoint and a controlled clock.
/// </summary>
[Property("Requirement", "provider-replay-and-deadlines")]
public sealed class ProviderResilienceTests
{
    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;
    private static readonly Uri s_ado = new("https://dev.azure.com/northwind");
    private static readonly Uri s_adoApi = new("https://dev.azure.com/northwind/_apis/probe");
    private static readonly Uri s_gitHubApi = new("https://api.github.com/probe");

    [Test]
    public async Task GitHub_RepositoryPagesShareTheOperationDeadline()
    {
        const string page = """{"data":{"repositoryOwner":{"repositories":{"nodes":[],"pageInfo":{"hasNextPage":true,"endCursor":"two"}}}}}""";
        var clock = new FakeTimeProvider();
        var first = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var second = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var endpoint = new ScriptedEndpoint(async (attempt, _, token) =>
        {
            if (attempt == 1)
            {
                await first.Task.WaitAsync(token);
                return Response(HttpStatusCode.OK, json: page);
            }

            second.SetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return Response(HttpStatusCode.OK);
        });
        using var transport = new GitHubTransport(endpoint, clock);
        var connector = GitHubConnector.Create(transport, new FixedProviderCredentials(() => "synthetic-token"), clock: clock);

        Task<IReadOnlyList<RepositoryInfoDto>> request = connector.Repositories.ListAsync("team", Cancellation);
        clock.Advance(TimeSpan.FromSeconds(90));
        first.SetResult();
        await second.Task.WaitAsync(TimeSpan.FromSeconds(5), Cancellation);
        clock.Advance(TimeSpan.FromSeconds(10));

        PullRequestAccessException failure = (await Assert.That(() => request.WaitAsync(TimeSpan.FromSeconds(5), Cancellation))
            .ThrowsExactly<PullRequestAccessException>())!;
        await Assert.That(failure.Kind).IsEqualTo(PullRequestFailureKind.Unavailable);
        await Assert.That(endpoint.Attempts).IsEqualTo(2);
    }

    [Test]
    public async Task GitHub_ReadRetriesInterruptedBody()
    {
        var clock = new RetryTestClock();
        using var endpoint = new ScriptedEndpoint((attempt, _, _) => Task.FromResult(attempt == 1
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ControlledBody(interrupt: true) }
            : Response(HttpStatusCode.OK, json: "[]")));
        using ServiceProvider services = Sut(true, clock, endpoint);
        Task<IReadOnlyList<PullRequestPreviewDto>> request = services.GetRequiredService<GitHubConnector>()
            .PullRequests.ListActiveAsync("https://github.com/team/repo", Cancellation);

        TimeSpan delay = await clock.RetryScheduled.WaitAsync(TimeSpan.FromSeconds(5), Cancellation);
        clock.Advance(delay);

        await Assert.That(await request.WaitAsync(TimeSpan.FromSeconds(5), Cancellation)).IsEmpty();
        await Assert.That(endpoint.Attempts).IsEqualTo(2);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Ado_BufferedRequest_UsesTheOperationTokenForSendAndBody(bool stallBody)
    {
        var clock = new FakeTimeProvider();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var endpoint = new ScriptedEndpoint(async (_, _, token) =>
        {
            if (stallBody)
            {
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ControlledBody(false, started) };
            }

            started.SetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return Response(HttpStatusCode.OK);
        });
        using var sender = new HttpMessageInvoker(endpoint, false);
        using var message = new HttpRequestMessage(HttpMethod.Get, s_adoApi);
        using var operation = new ProviderOperation(clock, TimeSpan.FromSeconds(1), Cancellation);
        Task<HttpResponseMessage> pending = ProviderRequest.SendBufferedAsync(sender, message, operation, true, null, 1024, Cancellation);

        await started.Task.WaitAsync(TimeSpan.FromSeconds(5), Cancellation);
        clock.Advance(TimeSpan.FromSeconds(1));

        await Assert.That(() => pending.WaitAsync(TimeSpan.FromSeconds(5), Cancellation)).Throws<OperationCanceledException>();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Read_EndsWithTheTokenOfItsOwnRequestWhileTheOperationContinues(bool stallBody)
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var endpoint = new ScriptedEndpoint(async (_, _, token) =>
        {
            if (!stallBody)
            {
                started.SetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
            }

            return Response(HttpStatusCode.OK);
        });
        using var sender = new HttpMessageInvoker(endpoint, false);
        using var message = new HttpRequestMessage(HttpMethod.Get, s_gitHubApi);
        using var operation = new ProviderOperation(TimeProvider.System, TimeSpan.FromSeconds(100), Cancellation);
        using var request = CancellationTokenSource.CreateLinkedTokenSource(Cancellation);

        async Task<HttpStatusCode> ReadBodyAsync(HttpResponseMessage response, CancellationToken token)
        {
            started.SetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return response.StatusCode;
        }

        Task<HttpStatusCode> pending = ProviderRequest.ReadAsync(sender, message, operation, true, null, ReadBodyAsync, request.Token);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5), Cancellation);
        await request.CancelAsync();

        await Assert.That(() => pending.WaitAsync(TimeSpan.FromSeconds(5), Cancellation)).Throws<OperationCanceledException>();
        await Assert.That(operation.Token.IsCancellationRequested).IsFalse();
    }

    private sealed class ControlledBody(bool interrupt, TaskCompletionSource? started = null) : HttpContent
    {
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            SerializeToStreamAsync(stream, context, CancellationToken.None);

        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context, CancellationToken cancellationToken)
        {
            if (interrupt)
            {
                throw new IOException("Synthetic interrupted body");
            }

            started!.SetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        }

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }

    [Test]
    [Arguments(true, 2)]
    [Arguments(false, 3)]
    public async Task Read_RetriesAThrottleAtTheAdvertisedTime(bool gitHub, int seconds)
    {
        var clock = new FakeTimeProvider();
        using var endpoint = new ScriptedEndpoint((attempt, _, _) => Task.FromResult(
            attempt == 1 ? Response(HttpStatusCode.TooManyRequests, seconds) : Response(HttpStatusCode.OK)));
        using ServiceProvider services = Sut(gitHub, clock, endpoint);
        DateTimeOffset started = clock.GetUtcNow();

        Task<HttpStatusCode> pending = ReadAsync(services, gitHub, TimeSpan.FromSeconds(10), Cancellation);
        await Assert.That(endpoint.Attempts).IsEqualTo(1);
        clock.Advance(TimeSpan.FromSeconds(seconds) - TimeSpan.FromMilliseconds(1));
        await Assert.That(endpoint.Attempts).IsEqualTo(1);
        clock.Advance(TimeSpan.FromMilliseconds(1));

        await Assert.That(await pending.WaitAsync(TimeSpan.FromSeconds(5), Cancellation)).IsEqualTo(HttpStatusCode.OK);
        await Assert.That(endpoint.Attempts).IsEqualTo(2);
        await Assert.That(clock.GetUtcNow() - started).IsEqualTo(TimeSpan.FromSeconds(seconds));
    }

    [Test]
    [Arguments(HttpStatusCode.Forbidden, 60, PullRequestFailureKind.RateLimit, "60 seconds")]
    [Arguments(HttpStatusCode.Forbidden, null, PullRequestFailureKind.Permission, "permission")]
    public async Task GitHub_RefusesLongThrottlesAndOrdinaryForbiddenResponses(HttpStatusCode status, int? seconds,
        PullRequestFailureKind kind, string message)
    {
        var clock = new FakeTimeProvider();
        using var endpoint = new ScriptedEndpoint((_, _, _) => Task.FromResult(Response(status, seconds)));
        using ServiceProvider services = Sut(true, clock, endpoint);
        GitHubConnector gitHub = services.GetRequiredService<GitHubConnector>();

        PullRequestAccessException failure = (await Assert.That(() =>
            gitHub.PullRequests.ListActiveAsync("https://github.com/team/repo", Cancellation))
            .ThrowsExactly<PullRequestAccessException>())!;
        await Assert.That(failure.Kind).IsEqualTo(kind);
        await Assert.That(failure.Message).Contains(message, StringComparison.OrdinalIgnoreCase);
        await Assert.That(endpoint.Attempts).IsEqualTo(1);
    }

    [Test]
    public async Task GitHub_UsesThreeAttemptsAndKeepsTheFinalThrottle()
    {
        var clock = new FakeTimeProvider();
        using var endpoint = new ScriptedEndpoint((_, _, _) => Task.FromResult(Response(HttpStatusCode.TooManyRequests, 2)));
        using ServiceProvider services = Sut(true, clock, endpoint);
        Task<IReadOnlyList<PullRequestPreviewDto>> request = services.GetRequiredService<GitHubConnector>()
            .PullRequests.ListActiveAsync("https://github.com/team/repo", Cancellation);

        clock.Advance(TimeSpan.FromSeconds(2));
        await Assert.That(endpoint.Attempts).IsEqualTo(2);
        clock.Advance(TimeSpan.FromSeconds(2));

        PullRequestAccessException failure = (await Assert.That(() => request.WaitAsync(TimeSpan.FromSeconds(5), Cancellation))
            .ThrowsExactly<PullRequestAccessException>())!;
        await Assert.That(failure.Kind).IsEqualTo(PullRequestFailureKind.RateLimit);
        await Assert.That(endpoint.Attempts).IsEqualTo(3);
    }

    [Test]
    public async Task GitHub_ReplaysAGraphQlQueryWithItsOriginalMethodAndCredential()
    {
        var clock = new FakeTimeProvider();
        var methods = new List<HttpMethod>();
        using var endpoint = new ScriptedEndpoint((attempt, request, _) =>
        {
            methods.Add(request.Method);
            if (request.RequestUri?.AbsolutePath != "/graphql" || request.Headers.Authorization?.Parameter != "synthetic-token")
            {
                throw new InvalidOperationException("The graph query left the expected provider boundary.");
            }
            return Task.FromResult(attempt == 1 ? Response(HttpStatusCode.BadGateway, 1)
                : Response(HttpStatusCode.OK, json: """{"data":{"repositoryOwner":{"repositories":{"nodes":[],"pageInfo":{"hasNextPage":false,"endCursor":null}}}}}"""));
        });
        using ServiceProvider services = Sut(true, clock, endpoint);
        Task<IReadOnlyList<RepositoryInfoDto>> request = services.GetRequiredService<GitHubConnector>()
            .Repositories.ListAsync("team", Cancellation);

        clock.Advance(TimeSpan.FromSeconds(1));

        await Assert.That(await request.WaitAsync(TimeSpan.FromSeconds(5), Cancellation)).IsEmpty();
        await Assert.That(methods).IsEquivalentTo(new[] { HttpMethod.Post, HttpMethod.Post }, CollectionOrdering.Matching);
    }

    [Test]
    [Arguments(ProviderEndpoint.GitHub, false)]
    [Arguments(ProviderEndpoint.AzureDevOps, false)]
    [Arguments(ProviderEndpoint.GitHub, true)]
    [Arguments(ProviderEndpoint.AzureDevOps, true)]
    public async Task Pipeline_SendsUnmarkedRequestsOnce(ProviderEndpoint side, bool networkFault)
    {
        var clock = new FakeTimeProvider();
        using var endpoint = new ScriptedEndpoint((_, _, _) => networkFault
            ? throw new HttpRequestException("synthetic transport fault")
            : Task.FromResult(Response(HttpStatusCode.ServiceUnavailable, 0)));
        using ServiceProvider services = Sut(side == ProviderEndpoint.GitHub, clock, endpoint);
        using var sender = new HttpMessageInvoker(services.GetRequiredKeyedService<ProviderPipeline>(side), false);
        using var request = new HttpRequestMessage(HttpMethod.Post, side == ProviderEndpoint.GitHub ? s_gitHubApi : s_adoApi);

        if (networkFault)
        {
            await Assert.That(() => sender.SendAsync(request, Cancellation)).ThrowsExactly<HttpRequestException>();
        }
        else
        {
            using HttpResponseMessage response = await sender.SendAsync(request, Cancellation);
            await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.ServiceUnavailable);
        }
        await Assert.That(endpoint.Attempts).IsEqualTo(1);
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task HostedRead_EndsAtItsBudgetAndPreservesCallerCancellation(bool gitHub)
    {
        var clock = new FakeTimeProvider();
        using var endpoint = new ScriptedEndpoint(async (_, _, token) =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return Response(HttpStatusCode.OK);
        });
        using ServiceProvider services = Sut(gitHub, clock, endpoint);
        Task<HttpStatusCode> pending = ReadAsync(services, gitHub, TimeSpan.FromSeconds(10), Cancellation);
        clock.Advance(TimeSpan.FromSeconds(10));

        await Assert.That(() => pending.WaitAsync(TimeSpan.FromSeconds(5), Cancellation))
            .ThrowsExactly<ProviderUnreachableException>();
        await Assert.That(endpoint.Attempts).IsEqualTo(1);

        using var caller = new CancellationTokenSource();
        caller.Cancel();
        OperationCanceledException cancelled = (await Assert.That(() => ReadAsync(services, gitHub, TimeSpan.FromSeconds(10), caller.Token))
            .ThrowsExactly<OperationCanceledException>())!;
        await Assert.That(cancelled.CancellationToken).IsEqualTo(caller.Token);
        await Assert.That(endpoint.Attempts).IsEqualTo(1);
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Read_PreservesTheLastResponseWhenTheBudgetCannotFitTheWait(bool gitHub)
    {
        var clock = new FakeTimeProvider();
        using var endpoint = new ScriptedEndpoint((_, _, _) => Task.FromResult(Response(HttpStatusCode.TooManyRequests, 3)));
        using ServiceProvider services = Sut(gitHub, clock, endpoint);

        HttpStatusCode status = await ReadAsync(services, gitHub, TimeSpan.FromSeconds(2), Cancellation)
            .WaitAsync(TimeSpan.FromSeconds(5), Cancellation);

        await Assert.That(status).IsEqualTo(HttpStatusCode.TooManyRequests);
        await Assert.That(endpoint.Attempts).IsEqualTo(1);
    }

    [Test]
    public async Task Read_RetriesAfterThirtySecondAttemptTimeout()
    {
        var clock = new RetryTestClock();
        using var endpoint = new ScriptedEndpoint(async (attempt, _, token) =>
        {
            if (attempt == 1)
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
            }
            return Response(HttpStatusCode.OK);
        });
        using ServiceProvider services = Sut(true, clock, endpoint);
        Task<HttpStatusCode> pending = ReadAsync(services, true, TimeSpan.FromSeconds(100), Cancellation);
        clock.Advance(TimeSpan.FromSeconds(30));
        TimeSpan delay = await clock.RetryScheduled.WaitAsync(TimeSpan.FromSeconds(5), Cancellation);
        clock.Advance(delay);

        await Assert.That(await pending.WaitAsync(TimeSpan.FromSeconds(5), Cancellation)).IsEqualTo(HttpStatusCode.OK);
        await Assert.That(endpoint.Attempts).IsEqualTo(2);
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Read_RetriesAStalledResponseBodyWithoutWritingToTheCallerSpan(bool gitHub)
    {
        var clock = new RetryTestClock();
        int bodyReads = 0;
        using var endpoint = new ScriptedEndpoint((_, _, _) => Task.FromResult(Response(HttpStatusCode.OK)));
        using ServiceProvider services = Sut(gitHub, clock, endpoint);
        using Activity caller = new Activity("caller").Start();
        var credential = new ProviderCredential(gitHub ? "GitHub" : "AzureDevOps", ProviderGrant.Workspace, "synthetic-token");

        async Task<HttpStatusCode> ReadBodyAsync(HttpResponseMessage response, CancellationToken token)
        {
            if (++bodyReads == 1)
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
            }
            return response.StatusCode;
        }

        Task<HttpStatusCode> pending = gitHub
            ? services.GetRequiredService<GitHubTransport>().ReadAsync(s_gitHubApi, "/probe", "application/json", credential,
                TimeSpan.FromSeconds(100), ReadBodyAsync, Cancellation)
            : services.GetRequiredService<AdoTransport>().ReadAsync(s_ado, s_adoApi, "/probe", "application/json", credential,
                TimeSpan.FromSeconds(100), ReadBodyAsync, Cancellation);
        clock.Advance(TimeSpan.FromSeconds(30));
        TimeSpan delay = await clock.RetryScheduled.WaitAsync(TimeSpan.FromSeconds(5), Cancellation);
        clock.Advance(delay);

        await Assert.That(await pending.WaitAsync(TimeSpan.FromSeconds(5), Cancellation)).IsEqualTo(HttpStatusCode.OK);
        await Assert.That(endpoint.Attempts).IsEqualTo(2);
        await Assert.That(caller.GetTagItem("http.request.resend_count")).IsNull();
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task WorkspaceDisposal_ReleasesThePrimaryHandlerExactlyOnce(bool gitHub)
    {
        var endpoint = new ScriptedEndpoint((_, _, _) => Task.FromResult(Response(HttpStatusCode.OK)));
        using (ServiceProvider services = Sut(gitHub, TimeProvider.System, endpoint))
        {
            await Assert.That(await ReadAsync(services, gitHub, TimeSpan.FromSeconds(10), Cancellation))
                .IsEqualTo(HttpStatusCode.OK);
            await Assert.That(endpoint.Disposals).IsEqualTo(0);
        }

        await Assert.That(endpoint.Disposals).IsEqualTo(1);
    }

    private static Task<HttpStatusCode> ReadAsync(IServiceProvider services, bool gitHub, TimeSpan budget, CancellationToken token)
    {
        var credential = new ProviderCredential(gitHub ? "GitHub" : "AzureDevOps", ProviderGrant.Workspace, "synthetic-token");
        return gitHub
            ? services.GetRequiredService<GitHubTransport>().ReadAsync(s_gitHubApi, "/probe", "application/json", credential, budget, Status, token)
            : services.GetRequiredService<AdoTransport>().ReadAsync(s_ado, s_adoApi, "/probe", "application/json", credential, budget, Status, token);
    }

    private static Task<HttpStatusCode> Status(HttpResponseMessage response, CancellationToken token) => Task.FromResult(response.StatusCode);

    internal static ServiceProvider Sut(bool gitHub, TimeProvider clock, HttpMessageHandler endpoint)
    {
        var services = new ServiceCollection();
        services.AddSingleton(clock);
        services.AddSingleton<IProviderCredentials>(new FixedProviderCredentials(() => "synthetic-token"));
        new WorkspaceModule(NoDatabase.Path).ConfigureServices(services);
        services.UseScriptedProvider(gitHub ? ProviderEndpoint.GitHub : ProviderEndpoint.AzureDevOps, () => endpoint);
        return services.BuildServiceProvider();
    }

    internal static HttpResponseMessage Response(HttpStatusCode status, int? retryAfter = null, string json = "{}")
    {
        var response = new HttpResponseMessage(status) { Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json") };
        if (retryAfter is { } seconds)
        {
            response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(seconds));
        }
        return response;
    }

    internal sealed class RetryTestClock : TimeProvider
    {
        private readonly FakeTimeProvider _clock = new();
        private readonly TaskCompletionSource<TimeSpan> _retry = new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal Task<TimeSpan> RetryScheduled => _retry.Task;

        public override DateTimeOffset GetUtcNow() => _clock.GetUtcNow();
        public override long GetTimestamp() => _clock.GetTimestamp();
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            ITimer timer = _clock.CreateTimer(callback, state, dueTime, period);
            if (dueTime > TimeSpan.Zero && dueTime < TimeSpan.FromSeconds(1))
            {
                _retry.TrySetResult(dueTime);
            }
            return timer;
        }

        internal void Advance(TimeSpan span) => _clock.Advance(span);
    }

    internal sealed class ScriptedEndpoint(Func<int, HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        private int _attempts;
        private int _disposals;
        internal int Attempts => Volatile.Read(ref _attempts);
        internal int Disposals => Volatile.Read(ref _disposals);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            HttpResponseMessage response = await send(Interlocked.Increment(ref _attempts), request, cancellationToken);
            response.RequestMessage = request;
            return response;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                Interlocked.Increment(ref _disposals);
            }
            base.Dispose(disposing);
        }
    }
}
