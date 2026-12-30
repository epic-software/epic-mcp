using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using Epic.Connectors.Ado;
using Epic.Connectors.Ado.Transport;
using Epic.Connectors.GitHub;
using Epic.Connectors.GitHub.Transport;
using Epic.Providers.Http;
using Epic.Workspace.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace Epic.Connectors.Tests;

/// <summary>
/// Proves that a request without a usable answer says what stopped it, in a word of the transport and never in
/// the words of the provider, and that the pipeline treats each cause as it should.
/// </summary>
[Property("Requirement", "provider-replay-and-deadlines")]
public sealed class ProviderFailureCauseTests
{
    private const string ProviderText = "private provider text";
    private static readonly Uri s_ado = new("https://dev.azure.com/northwind");
    private static readonly Uri s_adoApi = new("https://dev.azure.com/northwind/_apis/probe");
    private static readonly Uri s_gitHubApi = new("https://api.github.com/probe");
    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    [Test]
    [Arguments(HttpRequestError.NameResolutionError, ProviderFailureCause.NameResolution)]
    [Arguments(HttpRequestError.ConnectionError, ProviderFailureCause.Connection)]
    [Arguments(HttpRequestError.SecureConnectionError, ProviderFailureCause.SecureConnection)]
    [Arguments(HttpRequestError.ProxyTunnelError, ProviderFailureCause.Proxy)]
    [Arguments(HttpRequestError.ResponseEnded, ProviderFailureCause.ResponseEnded)]
    [Arguments(HttpRequestError.HttpProtocolError, ProviderFailureCause.Protocol)]
    [Arguments(HttpRequestError.Unknown, ProviderFailureCause.Unknown)]
    public async Task Read_ThatGetsNoAnswer_ReportsWhatStoppedItAndNoProviderText(HttpRequestError error, ProviderFailureCause cause)
    {
        foreach (bool gitHub in new[] { true, false })
        {
            // Each transport gets a listener of its own, so that its request is the only one it hears in this trace.
            var reported = new ConcurrentQueue<Activity>();
            using ActivityListener listener = Listen(reported);
            using Activity trace = new Activity("test").Start();
            using var endpoint = new ProviderResilienceTests.ScriptedEndpoint((_, _, _) => throw new HttpRequestException(error, ProviderText));

            ProviderUnreachableException failure = (await Assert.That(() => ReadAsync(gitHub, endpoint, TimeProvider.System, TimeSpan.FromSeconds(10)))
                .ThrowsExactly<ProviderUnreachableException>())!;

            await Assert.That(failure.Cause).IsEqualTo(cause);
            await Assert.That(failure.RequestDispatched).IsTrue();
            await Assert.That(failure.ToString()).DoesNotContain(ProviderText, StringComparison.Ordinal);
            Activity request = (await Assert.That(reported.Where(activity => activity.TraceId == trace.TraceId)).HasSingleItem())!;
            await Assert.That(request.GetTagItem("epic.failure.cause")).IsEqualTo(cause.ToString());
            await Assert.That(request.GetTagItem("error.type")).IsEqualTo("System.Net.Http.HttpRequestException");
            await Assert.That(endpoint.Attempts).IsEqualTo(1);
        }
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Read_ThatOutlivesItsBudget_ReportsTheDeadline(bool gitHub)
    {
        var clock = new FakeTimeProvider();
        using var endpoint = new ProviderResilienceTests.ScriptedEndpoint(StallAsync);

        Task<HttpStatusCode> pending = ReadAsync(gitHub, endpoint, clock, TimeSpan.FromSeconds(10));
        clock.Advance(TimeSpan.FromSeconds(10));

        ProviderUnreachableException failure = (await Assert.That(() => pending.WaitAsync(TimeSpan.FromSeconds(5), Cancellation))
            .ThrowsExactly<ProviderUnreachableException>())!;
        await Assert.That(failure.Cause).IsEqualTo(ProviderFailureCause.OperationDeadline);
    }

    [Test]
    public async Task Read_WhoseAttemptRunsOutOfTime_ReportsTheAttemptTimeout()
    {
        var clock = new FakeTimeProvider();
        using var endpoint = new ProviderResilienceTests.ScriptedEndpoint(StallAsync);
        using ServiceProvider services = ProviderResilienceTests.Sut(true, clock, endpoint);

        // The budget leaves no room for the wait before a second attempt, so the first attempt is the last.
        Task<HttpStatusCode> pending = services.GetRequiredService<GitHubTransport>().ReadAsync(s_gitHubApi, "/probe", "application/json",
            Credential(gitHub: true), TimeSpan.FromSeconds(30.1), Status, Cancellation);
        clock.Advance(TimeSpan.FromSeconds(30));

        ProviderUnreachableException failure = (await Assert.That(() => pending.WaitAsync(TimeSpan.FromSeconds(5), Cancellation))
            .ThrowsExactly<ProviderUnreachableException>())!;
        await Assert.That(failure.Cause).IsEqualTo(ProviderFailureCause.AttemptTimeout);
        await Assert.That(endpoint.Attempts).IsEqualTo(1);
    }

    /// <summary>
    /// Uses the real socket handler, because the shape of its connect timeout is what the pipeline has to know.
    /// </summary>
    [Test]
    public async Task Read_WhoseConnectionTimesOut_IsSentAgainAndReportsTheConnectTimeout()
    {
        int connects = 0;
        using var primary = new SocketsHttpHandler
        {
            ConnectTimeout = TimeSpan.FromMilliseconds(50),
            ConnectCallback = async (_, token) =>
            {
                Interlocked.Increment(ref connects);
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
                throw new UnreachableException();
            }
        };
        using ServiceProvider services = ProviderResilienceTests.Sut(false, TimeProvider.System, primary);

        ProviderUnreachableException failure = (await Assert.That(() => services.GetRequiredService<AdoTransport>().ReadAsync(
            s_ado, s_adoApi, "/probe", "application/json", Credential(gitHub: false), TimeSpan.FromSeconds(10), Status, Cancellation))
            .ThrowsExactly<ProviderUnreachableException>())!;

        await Assert.That(failure.Cause).IsEqualTo(ProviderFailureCause.ConnectTimeout);
        await Assert.That(Volatile.Read(ref connects)).IsEqualTo(3);
    }

    [Test]
    public async Task BufferedAnswer_BeyondItsLimit_IsRefusedWithoutAnotherAttempt()
    {
        var clock = new FakeTimeProvider();
        using var endpoint = new ProviderResilienceTests.ScriptedEndpoint((_, _, _) => Task.FromResult(Undeclared(64)));
        using ServiceProvider services = ProviderResilienceTests.Sut(false, clock, endpoint);
        using var sender = new HttpMessageInvoker(services.GetRequiredKeyedService<ProviderPipeline>(ProviderEndpoint.AzureDevOps), false);
        using var request = new HttpRequestMessage(HttpMethod.Get, s_adoApi);
        using var operation = new ProviderOperation(clock, TimeSpan.FromSeconds(10), Cancellation);

        ProviderResponseTooLargeException failure = (await Assert.That(() => ProviderRequest.SendBufferedAsync(sender, request, operation,
            replaySafe: true, activity: null, responseLimit: 16, Cancellation).WaitAsync(TimeSpan.FromSeconds(5), Cancellation))
            .ThrowsExactly<ProviderResponseTooLargeException>())!;

        await Assert.That(failure.Limit).IsEqualTo(16);
        await Assert.That(endpoint.Attempts).IsEqualTo(1);
    }

    [Test]
    public async Task BufferedAnswer_WithinItsLimit_IsReadIntoMemory()
    {
        var clock = new FakeTimeProvider();
        using var endpoint = new ProviderResilienceTests.ScriptedEndpoint((_, _, _) => Task.FromResult(Undeclared(16)));
        using ServiceProvider services = ProviderResilienceTests.Sut(false, clock, endpoint);
        using var sender = new HttpMessageInvoker(services.GetRequiredKeyedService<ProviderPipeline>(ProviderEndpoint.AzureDevOps), false);
        using var request = new HttpRequestMessage(HttpMethod.Get, s_adoApi);
        using var operation = new ProviderOperation(clock, TimeSpan.FromSeconds(10), Cancellation);

        using HttpResponseMessage response = await ProviderRequest.SendBufferedAsync(sender, request, operation,
            replaySafe: true, activity: null, responseLimit: 16, Cancellation);

        await Assert.That((await response.Content.ReadAsByteArrayAsync(Cancellation)).Length).IsEqualTo(16);
        await Assert.That(endpoint.Attempts).IsEqualTo(1);
    }

    // Sends through a transport without the retry pipeline, so that one fault is one attempt.
    private static async Task<HttpStatusCode> ReadAsync(bool gitHub, HttpMessageHandler endpoint, TimeProvider clock, TimeSpan budget)
    {
        if (gitHub)
        {
            using var transport = new GitHubTransport(endpoint, clock);
            return await transport.ReadAsync(s_gitHubApi, "/probe", "application/json", Credential(gitHub), budget, Status, Cancellation);
        }

        using var ado = new AdoTransport(endpoint, clock);
        return await ado.ReadAsync(s_ado, s_adoApi, "/probe", "application/json", Credential(gitHub), budget, Status, Cancellation);
    }

    private static ProviderCredential Credential(bool gitHub) =>
        new(gitHub ? "GitHub" : "AzureDevOps", ProviderGrant.Workspace, "synthetic-token");

    private static Task<HttpStatusCode> Status(HttpResponseMessage response, CancellationToken token) => Task.FromResult(response.StatusCode);

    private static async Task<HttpResponseMessage> StallAsync(int attempt, HttpRequestMessage request, CancellationToken token)
    {
        await Task.Delay(Timeout.InfiniteTimeSpan, token);
        return ProviderResilienceTests.Response(HttpStatusCode.OK);
    }

    private static HttpResponseMessage Undeclared(int length) => new(HttpStatusCode.OK) { Content = new UndeclaredContent(new byte[length]) };

    private static ActivityListener Listen(ConcurrentQueue<Activity> reported)
    {
        var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name is GitHubConnector.ActivitySourceName or AdoConnector.ActivitySourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStopped = reported.Enqueue
        };
        ActivitySource.AddActivityListener(listener);
        return listener;
    }

    // Sends a body without declaring its length, as a chunked answer does.
    private sealed class UndeclaredContent(byte[] body) : HttpContent
    {
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) => stream.WriteAsync(body).AsTask();

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }
}
