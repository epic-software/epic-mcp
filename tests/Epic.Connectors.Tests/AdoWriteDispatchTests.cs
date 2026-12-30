using System.Net;
using Epic.Connectors.Ado;
using Epic.Connectors.Ado.Rest.Addresses;
using Epic.Connectors.Ado.Transport;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.TeamFoundation.SourceControl.WebApi;

namespace Epic.Connectors.Tests;

/// <summary>
/// Proves over the real transport and SDK client when a failed Azure DevOps write counts as possibly completed.
/// </summary>
/// <remarks>
/// The connector tests substitute the connection, so no request of theirs passes the transport. These tests
/// send the SDK's own requests through it: the location discovery with OPTIONS and the write with POST.
/// </remarks>
[Property("Requirement", "provider-replay-and-deadlines")]
public sealed class AdoWriteDispatchTests
{
    internal const string Locations = """
        {"count":2,"value":[
          {"id":"c4c5a7e6-e9f3-4730-a92b-84baacff694b","area":"git","resourceName":"fileDiffs",
           "routeTemplate":"{project}/_apis/git/repositories/{repositoryId}/diffs/files","resourceVersion":1,
           "minVersion":"5.0","maxVersion":"7.2","releasedVersion":"0.0"},
          {"id":"ab6e2e5d-a0b7-4153-b64a-a4efe0d49449","area":"git","resourceName":"pullRequestThreads",
           "routeTemplate":"{project}/_apis/git/repositories/{repositoryId}/pullRequests/{pullRequestId}/threads/{threadId}",
           "resourceVersion":1,"minVersion":"5.0","maxVersion":"7.2","releasedVersion":"0.0"}]}
        """;
    private static readonly Uri s_endpoint = new("https://dev.azure.com/northwind");
    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    [Test]
    public async Task FailedLocationDiscovery_LeavesNoDoubtAboutTheWrite()
    {
        var api = new ThreadApi { Discover = _ => ProviderResilienceTests.Response(HttpStatusCode.ServiceUnavailable) };
        using ProviderResilienceTests.ScriptedEndpoint endpoint = api.Endpoint();
        using var sut = new AdoTransport(endpoint, TimeProvider.System);

        PullRequestAccessException failure = (await Assert.That(() => PostThreadAsync(sut))
            .ThrowsExactly<PullRequestAccessException>())!;

        await Assert.That(failure.Kind).IsEqualTo(PullRequestFailureKind.Unavailable);
        await Assert.That(failure.WriteMayHaveCompleted).IsFalse();
        await Assert.That(api.Discoveries).IsEqualTo(1);
        await Assert.That(api.Writes).IsEqualTo(0);
    }

    [Test]
    [Arguments(HttpStatusCode.ServiceUnavailable, PullRequestFailureKind.Unavailable, true)]
    [Arguments(HttpStatusCode.InternalServerError, PullRequestFailureKind.Unavailable, true)]
    [Arguments(HttpStatusCode.BadRequest, PullRequestFailureKind.Validation, false)]
    public async Task AnsweredWrite_IsInDoubtOnlyWithoutAUsableAnswer(HttpStatusCode status, PullRequestFailureKind kind, bool inDoubt)
    {
        var api = new ThreadApi { Write = _ => Task.FromResult(ProviderResilienceTests.Response(status)) };
        using ProviderResilienceTests.ScriptedEndpoint endpoint = api.Endpoint();
        using var sut = new AdoTransport(endpoint, TimeProvider.System);

        PullRequestAccessException failure = (await Assert.That(() => PostThreadAsync(sut))
            .ThrowsExactly<PullRequestAccessException>())!;

        await Assert.That(failure.Kind).IsEqualTo(kind);
        await Assert.That(failure.WriteMayHaveCompleted).IsEqualTo(inDoubt);
        await Assert.That(api.Writes).IsEqualTo(1);
    }

    [Test]
    public async Task WriteLostInTransit_MayHaveCompleted()
    {
        var api = new ThreadApi { Write = _ => Task.FromException<HttpResponseMessage>(new HttpRequestException("The connection was reset.")) };
        using ProviderResilienceTests.ScriptedEndpoint endpoint = api.Endpoint();
        using var sut = new AdoTransport(endpoint, TimeProvider.System);

        PullRequestAccessException failure = (await Assert.That(() => PostThreadAsync(sut))
            .ThrowsExactly<PullRequestAccessException>())!;

        await Assert.That(failure.Kind).IsEqualTo(PullRequestFailureKind.Unavailable);
        await Assert.That(failure.WriteMayHaveCompleted).IsTrue();
        await Assert.That(api.Writes).IsEqualTo(1);
    }

    [Test]
    public async Task WriteStep_ForgetsAPostOfThePreparingReads()
    {
        var api = new ThreadApi
        {
            Discover = attempt => attempt == 1
                ? ProviderResilienceTests.Response(HttpStatusCode.OK, json: Locations)
                : ProviderResilienceTests.Response(HttpStatusCode.ServiceUnavailable)
        };
        using ProviderResilienceTests.ScriptedEndpoint endpoint = api.Endpoint();
        using var sut = new AdoTransport(endpoint, TimeProvider.System);

        PullRequestAccessException failure = (await Assert.That(() => PostThreadAsync(sut, (git, token) => git.GetFileDiffsAsync(
            new FileDiffsCriteria { BaseVersionCommit = "base", TargetVersionCommit = "head", FileDiffParams = [] },
            "Sales", "repo", cancellationToken: token))).ThrowsExactly<PullRequestAccessException>())!;

        await Assert.That(failure.WriteMayHaveCompleted).IsFalse();
        await Assert.That(api.PostedReads).IsEqualTo(1);
        await Assert.That(api.Discoveries).IsEqualTo(2);
        await Assert.That(api.Writes).IsEqualTo(0);
    }

    [Test]
    public async Task LocationDiscovery_IsSentAgainAsARead()
    {
        var clock = new ProviderResilienceTests.RetryTestClock();
        var api = new ThreadApi
        {
            Discover = attempt => attempt == 1
                ? ProviderResilienceTests.Response(HttpStatusCode.ServiceUnavailable)
                : ProviderResilienceTests.Response(HttpStatusCode.OK, json: Locations)
        };
        using ProviderResilienceTests.ScriptedEndpoint endpoint = api.Endpoint();
        using ServiceProvider services = ProviderResilienceTests.Sut(false, clock, endpoint);

        Task<bool> pending = PostThreadAsync(services.GetRequiredService<AdoTransport>());
        TimeSpan delay = await clock.RetryScheduled.WaitAsync(TimeSpan.FromSeconds(5), Cancellation);
        clock.Advance(delay);

        await Assert.That(await pending.WaitAsync(TimeSpan.FromSeconds(5), Cancellation)).IsTrue();
        await Assert.That(api.Discoveries).IsEqualTo(2);
        await Assert.That(api.Writes).IsEqualTo(1);
    }

    /// <summary>
    /// Runs a write the way the connector does: a session leases a transport connection, prepares and writes.
    /// </summary>
    /// <param name="transport">The transport whose SDK handler carries every request of the operation.</param>
    /// <param name="prepare">A read of the preparing step, on an SDK client of its own, or null for none.</param>
    /// <param name="clientAddress">
    /// The address the SDK client of the write sends to, or null for the admitted organization. Another address
    /// stands for a resource location that Azure DevOps reported outside the organization.
    /// </param>
    /// <param name="caller">The token of the caller, or null for the token of the test.</param>
    /// <returns><see langword="true"/> when Azure DevOps accepted the thread.</returns>
    internal static Task<bool> PostThreadAsync(AdoTransport transport, Func<GitHttpClient, CancellationToken, Task>? prepare = null,
        Uri? clientAddress = null, CancellationToken? caller = null)
    {
        AdoOrganizationUrl.TryCreate(s_endpoint, out AdoOrganizationUrl? organization);
        var session = new AdoSession(_ => ValueTask.FromResult<Uri?>(s_endpoint), transport,
            new FixedProviderCredentials(() => "synthetic-token"), missingTokenMessage: null, createConnection: null);
        return session.WriteAsync<AdoOrganizationUrl, bool>("PostThread", _ => ValueTask.FromResult(organization!), target => target,
            async (_, target, token) =>
            {
                if (prepare is not null)
                {
                    await UseClientAsync(transport, target, s_endpoint, git => prepare(git, token));
                }

                return () => UseClientAsync(transport, target, clientAddress ?? s_endpoint, git => git.CreateThreadAsync(
                    new GitPullRequestCommentThread(), "Sales", "repo", 42, cancellationToken: token));
            }, caller ?? Cancellation);
    }

    // Every step gets a fresh client, so each one discovers the resource locations before its first request.
    private static async Task<bool> UseClientAsync(AdoTransport transport, AdoOrganizationUrl organization, Uri address,
        Func<GitHttpClient, Task> use)
    {
        using HttpMessageHandler handler = transport.CreateSdkHandler(organization);
        using var git = new GitHttpClient(address, handler, disposeHandler: false);
        await use(git);
        return true;
    }

    /// <summary>
    /// Answers the three requests of a thread post and counts them by what they mean to Azure DevOps.
    /// </summary>
    internal sealed class ThreadApi
    {
        private int _discoveries;
        private int _postedReads;
        private int _writes;

        internal Func<int, HttpResponseMessage> Discover { get; init; } =
            _ => ProviderResilienceTests.Response(HttpStatusCode.OK, json: Locations);

        /// <summary>
        /// Answers the thread post. It receives the token the transport sends the request with.
        /// </summary>
        internal Func<CancellationToken, Task<HttpResponseMessage>> Write { get; init; } =
            _ => Task.FromResult(ProviderResilienceTests.Response(HttpStatusCode.OK));

        internal int Discoveries => Volatile.Read(ref _discoveries);
        internal int PostedReads => Volatile.Read(ref _postedReads);
        internal int Writes => Volatile.Read(ref _writes);

        internal ProviderResilienceTests.ScriptedEndpoint Endpoint() => new((_, request, token) =>
        {
            string path = request.RequestUri!.AbsolutePath;
            if (request.Method == HttpMethod.Options)
            {
                return Task.FromResult(Discover(Interlocked.Increment(ref _discoveries)));
            }

            if (request.Method == HttpMethod.Post && path.EndsWith("/diffs/files", StringComparison.Ordinal))
            {
                Interlocked.Increment(ref _postedReads);
                return Task.FromResult(ProviderResilienceTests.Response(HttpStatusCode.OK, json: """{"count":0,"value":[]}"""));
            }

            if (request.Method == HttpMethod.Post && path.EndsWith("/pullRequests/42/threads", StringComparison.Ordinal))
            {
                Interlocked.Increment(ref _writes);
                return Write(token);
            }

            throw new InvalidOperationException("The fixture expected a location discovery, a file diff or a thread post.");
        });
    }
}
