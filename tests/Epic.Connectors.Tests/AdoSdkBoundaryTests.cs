using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using Epic.Connectors.Ado;
using Epic.Connectors.Ado.Rest.Addresses;
using Epic.Connectors.Ado.Transport;
using Epic.Providers.Http;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace Epic.Connectors.Tests;

/// <summary>
/// Proves over the real transport and SDK client what an operation reports when a request may not be sent, when
/// its answer may not be accepted, and when its caller gives up.
/// </summary>
[Property("Requirement", "provider-replay-and-deadlines")]
public sealed class AdoSdkBoundaryTests
{
    private const long OversizedLength = 33L * 1024 * 1024;
    private const string ProviderText = "private provider text";
    private static readonly Uri s_endpoint = new("https://dev.azure.com/northwind");
    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    [Test]
    [Arguments("https://dev.azure.com/contoso")]
    [Arguments("https://contoso.visualstudio.com")]
    [Arguments("https://vssps.dev.azure.com/northwind")]
    public async Task AddressOutsideTheOrganization_IsAnUnusableAnswerAndSendsNothing(string address)
    {
        var api = new AdoWriteDispatchTests.ThreadApi();
        using ProviderResilienceTests.ScriptedEndpoint endpoint = api.Endpoint();
        using var sut = new AdoTransport(endpoint, TimeProvider.System);

        PullRequestAccessException failure = (await Assert.That(() => AdoWriteDispatchTests.PostThreadAsync(sut, clientAddress: new Uri(address)))
            .ThrowsExactly<PullRequestAccessException>())!;

        await Assert.That(failure.Kind).IsEqualTo(PullRequestFailureKind.InvalidResponse);
        await Assert.That(failure.Message).IsEqualTo("Azure DevOps returned an unsupported API address.");
        await Assert.That(failure.WriteMayHaveCompleted).IsFalse();
        await Assert.That(endpoint.Attempts).IsEqualTo(0);
    }

    [Test]
    public async Task OversizedAnswer_IsRefusedUnreadAndNotRequestedAgain()
    {
        var api = new AdoWriteDispatchTests.ThreadApi { Discover = _ => Oversized() };
        using ProviderResilienceTests.ScriptedEndpoint endpoint = api.Endpoint();
        using ServiceProvider services = ProviderResilienceTests.Sut(false, new FakeTimeProvider(), endpoint);

        PullRequestAccessException failure = (await Assert.That(() => AdoWriteDispatchTests.PostThreadAsync(
            services.GetRequiredService<AdoTransport>()).WaitAsync(TimeSpan.FromSeconds(5), Cancellation))
            .ThrowsExactly<PullRequestAccessException>())!;

        await Assert.That(failure.Kind).IsEqualTo(PullRequestFailureKind.InvalidResponse);
        await Assert.That(failure.Message).IsEqualTo("Azure DevOps returned more data than Epic accepts.");
        await Assert.That(failure.WriteMayHaveCompleted).IsFalse();
        await Assert.That(api.Discoveries).IsEqualTo(1);
        await Assert.That(api.Writes).IsEqualTo(0);
    }

    [Test]
    public async Task OversizedAnswerToAWrite_LeavesTheWriteInDoubt()
    {
        var api = new AdoWriteDispatchTests.ThreadApi { Write = _ => Task.FromResult(Oversized()) };
        using ProviderResilienceTests.ScriptedEndpoint endpoint = api.Endpoint();
        using var sut = new AdoTransport(endpoint, TimeProvider.System);

        PullRequestAccessException failure = (await Assert.That(() => AdoWriteDispatchTests.PostThreadAsync(sut))
            .ThrowsExactly<PullRequestAccessException>())!;

        await Assert.That(failure.Kind).IsEqualTo(PullRequestFailureKind.InvalidResponse);
        await Assert.That(failure.Message).StartsWith("Azure DevOps returned more data than Epic accepts.", StringComparison.Ordinal);
        await Assert.That(failure.WriteMayHaveCompleted).IsTrue();
        await Assert.That(api.Writes).IsEqualTo(1);
    }

    [Test]
    public async Task CallerCancellation_AfterTheWriteLeft_StopsTheRequestAndLeavesTheWriteInDoubt()
    {
        var reported = new ConcurrentQueue<Activity>();
        using ActivityListener listener = Listen(reported);
        using Activity trace = new Activity("test").Start();
        var stalled = new StalledSend();
        var api = new AdoWriteDispatchTests.ThreadApi { Write = stalled.SendAsync };
        using ProviderResilienceTests.ScriptedEndpoint endpoint = api.Endpoint();
        using ServiceProvider services = ProviderResilienceTests.Sut(false, TimeProvider.System, endpoint);
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(Cancellation);

        Task<bool> pending = AdoWriteDispatchTests.PostThreadAsync(services.GetRequiredService<AdoTransport>(), caller: caller.Token);
        await stalled.Sent.WaitAsync(TimeSpan.FromSeconds(5), Cancellation);
        caller.Cancel();

        PullRequestAccessException failure = (await Assert.That(() => pending.WaitAsync(TimeSpan.FromSeconds(5), Cancellation))
            .ThrowsExactly<PullRequestAccessException>())!;
        await Assert.That(failure.Kind).IsEqualTo(PullRequestFailureKind.Unavailable);
        await Assert.That(failure.WriteMayHaveCompleted).IsTrue();
        await stalled.Stopped.WaitAsync(TimeSpan.FromSeconds(5), Cancellation);
        await Assert.That(api.Writes).IsEqualTo(1);
        Activity operation = (await Assert.That(reported.Where(activity => activity.TraceId == trace.TraceId
            && activity.DisplayName == "PostThread")).HasSingleItem())!;
        await Assert.That(operation.GetTagItem("epic.failure.cause")).IsEqualTo("CallerCancelled");
    }

    [Test]
    public async Task CallerCancellation_BeforeTheWriteLeaves_ReturnsTheCallersTokenAndSendsNoWrite()
    {
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(Cancellation);
        var api = new AdoWriteDispatchTests.ThreadApi
        {
            Discover = _ =>
            {
                caller.Cancel();
                return ProviderResilienceTests.Response(HttpStatusCode.OK, json: AdoWriteDispatchTests.Locations);
            }
        };
        using ProviderResilienceTests.ScriptedEndpoint endpoint = api.Endpoint();
        using ServiceProvider services = ProviderResilienceTests.Sut(false, TimeProvider.System, endpoint);

        Task<bool> pending = AdoWriteDispatchTests.PostThreadAsync(services.GetRequiredService<AdoTransport>(), caller: caller.Token);

        OperationCanceledException cancelled = (await Assert.That(() => pending.WaitAsync(TimeSpan.FromSeconds(5), Cancellation))
            .ThrowsExactly<OperationCanceledException>())!;
        await Assert.That(cancelled.CancellationToken).IsEqualTo(caller.Token);
        await Assert.That(api.Discoveries).IsEqualTo(1);
        await Assert.That(api.Writes).IsEqualTo(0);
    }

    [Test]
    public async Task CallerCancellation_StopsARawCommitReadInFlight()
    {
        var stalled = new StalledSend();
        using var endpoint = new ProviderResilienceTests.ScriptedEndpoint((_, _, token) => stalled.SendAsync(token));
        using ServiceProvider services = ProviderResilienceTests.Sut(false, TimeProvider.System, endpoint);
        AdoOrganizationUrl.TryCreate(s_endpoint, out AdoOrganizationUrl? organization);
        var session = new AdoSession(_ => ValueTask.FromResult<Uri?>(s_endpoint), services.GetRequiredService<AdoTransport>(),
            new FixedProviderCredentials(() => "synthetic-token"), missingTokenMessage: null, createConnection: null);
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(Cancellation);

        Task<AdoPullRequestCommitPage> pending = session.ReadAsync<AdoOrganizationUrl, AdoPullRequestCommitPage>("ReadCommits",
            _ => ValueTask.FromResult(organization!), target => target,
            (connection, _, token) => ((IAdoPullRequestCommitPages)connection).ReadCommitPageAsync("Sales", "repo", 42, null, token),
            caller.Token);
        await stalled.Sent.WaitAsync(TimeSpan.FromSeconds(5), Cancellation);
        caller.Cancel();

        OperationCanceledException cancelled = (await Assert.That(() => pending.WaitAsync(TimeSpan.FromSeconds(5), Cancellation))
            .ThrowsExactly<OperationCanceledException>())!;
        await Assert.That(cancelled.CancellationToken).IsEqualTo(caller.Token);
        await stalled.Stopped.WaitAsync(TimeSpan.FromSeconds(5), Cancellation);
        await Assert.That(endpoint.Attempts).IsEqualTo(1);
    }

    [Test]
    public async Task LostWrite_ReportsWhatStoppedItOnTheOperationWithoutProviderText()
    {
        var reported = new ConcurrentQueue<Activity>();
        using ActivityListener listener = Listen(reported);
        using Activity trace = new Activity("test").Start();
        var api = new AdoWriteDispatchTests.ThreadApi
        {
            Write = _ => Task.FromException<HttpResponseMessage>(new HttpRequestException(HttpRequestError.ConnectionError, ProviderText))
        };
        using ProviderResilienceTests.ScriptedEndpoint endpoint = api.Endpoint();
        using var sut = new AdoTransport(endpoint, TimeProvider.System);

        PullRequestAccessException failure = (await Assert.That(() => AdoWriteDispatchTests.PostThreadAsync(sut))
            .ThrowsExactly<PullRequestAccessException>())!;

        Activity operation = (await Assert.That(reported.Where(activity => activity.TraceId == trace.TraceId
            && activity.DisplayName == "PostThread")).HasSingleItem())!;
        await Assert.That(operation.GetTagItem("epic.failure.cause")).IsEqualTo("Connection");
        await Assert.That(operation.GetTagItem("error.type")).IsEqualTo(typeof(ProviderUnreachableException).FullName);
        await Assert.That(failure.ToString()).DoesNotContain(ProviderText, StringComparison.Ordinal);
        foreach (Activity activity in reported.Where(activity => activity.TraceId == trace.TraceId))
        {
            foreach (KeyValuePair<string, object?> tag in activity.TagObjects)
            {
                await Assert.That(Convert.ToString(tag.Value, CultureInfo.InvariantCulture) ?? string.Empty)
                    .DoesNotContain(ProviderText, StringComparison.Ordinal);
            }
        }
    }

    [Test]
    public async Task SdkRequest_ThatOutlivesItsBudget_ReportsTheDeadlineOnTheOperation()
    {
        var reported = new ConcurrentQueue<Activity>();
        using ActivityListener listener = Listen(reported);
        using Activity trace = new Activity("test").Start();
        var clock = new FakeTimeProvider();
        var stalled = new StalledSend();
        var api = new AdoWriteDispatchTests.ThreadApi { Write = stalled.SendAsync };
        using ProviderResilienceTests.ScriptedEndpoint endpoint = api.Endpoint();
        using var sut = new AdoTransport(endpoint, clock);

        Task<bool> pending = AdoWriteDispatchTests.PostThreadAsync(sut);
        await stalled.Sent.WaitAsync(TimeSpan.FromSeconds(5), Cancellation);
        clock.Advance(TimeSpan.FromSeconds(100));

        PullRequestAccessException failure = (await Assert.That(() => pending.WaitAsync(TimeSpan.FromSeconds(5), Cancellation))
            .ThrowsExactly<PullRequestAccessException>())!;
        await Assert.That(failure.Kind).IsEqualTo(PullRequestFailureKind.Unavailable);
        await Assert.That(failure.WriteMayHaveCompleted).IsTrue();
        Activity operation = (await Assert.That(reported.Where(activity => activity.TraceId == trace.TraceId
            && activity.DisplayName == "PostThread")).HasSingleItem())!;
        await Assert.That(operation.GetTagItem("epic.failure.cause")).IsEqualTo("OperationDeadline");
    }

    private static HttpResponseMessage Oversized() => new(HttpStatusCode.OK) { Content = new DeclaredContent(OversizedLength) };

    private static ActivityListener Listen(ConcurrentQueue<Activity> reported)
    {
        var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == AdoConnector.ActivitySourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStopped = reported.Enqueue
        };
        ActivitySource.AddActivityListener(listener);
        return listener;
    }

    /// <summary>
    /// Holds a request until its token is cancelled, and tells the test when it arrived and when it was stopped.
    /// </summary>
    private sealed class StalledSend
    {
        private readonly TaskCompletionSource _sent = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal Task Sent => _sent.Task;

        internal Task Stopped => _stopped.Task;

        internal async Task<HttpResponseMessage> SendAsync(CancellationToken token)
        {
            _sent.TrySetResult();
            try
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
            }
            catch (OperationCanceledException)
            {
                _stopped.TrySetResult();
                throw;
            }

            return ProviderResilienceTests.Response(HttpStatusCode.OK);
        }
    }

    // Declares a length without holding the bytes, and fails the test when the body is read after all.
    private sealed class DeclaredContent(long length) : HttpContent
    {
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            throw new InvalidOperationException("An oversized body must not be read.");

        protected override bool TryComputeLength(out long computed)
        {
            computed = length;
            return true;
        }
    }
}
