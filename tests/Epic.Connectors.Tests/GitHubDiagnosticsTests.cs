using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Epic.Connectors.GitHub;
using Epic.Reviews.Contracts.PullRequests;

namespace Epic.Connectors.Tests;

/// <summary>
/// Verifies the activity data a host can log or export without retaining provider text.
/// </summary>
[Property("Requirement", "failure-tracing-operations")]
public sealed class GitHubDiagnosticsTests
{
    [Test]
    [Arguments("dns", "Unavailable", "NameResolutionError", "HostNotFound", null)]
    [Arguments("server", "Unavailable", null, null, null)]
    [Arguments("rejected", "Validation", null, null, null)]
    [Arguments("json", "InvalidResponse", null, null, "$[0].title")]
    [Arguments("json-key", "InvalidResponse", null, null, null)]
    public async Task ListAsync_FailedResponse_ReportsOnlyStructuralFacts(string failure, string kind, string? requestError,
        string? socketError, string? path, CancellationToken cancellationToken)
    {
        const string sentinel = "provider-body-secret";
        using var api = new GitHubTestApi
        {
            SendResponse = _ => failure switch
            {
                "dns" => Task.FromException<HttpResponseMessage>(new HttpRequestException(HttpRequestError.NameResolutionError,
                    sentinel, new SocketException((int)SocketError.HostNotFound))),
                "server" => Task.FromResult(Response(HttpStatusCode.InternalServerError, sentinel)),
                "rejected" => Task.FromResult(Response(HttpStatusCode.BadRequest, sentinel)),
                "json" => Task.FromResult(Response(HttpStatusCode.OK, """[{"title":123}]""")),
                _ => Task.FromResult(Response(HttpStatusCode.OK, """[{"provider-body-secret": }}]"""))
            }
        };
        using GitHubTestConnection connection = api.Connect();
        var recorded = new ConcurrentQueue<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == GitHubConnector.ActivitySourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStopped = recorded.Enqueue
        };
        ActivitySource.AddActivityListener(listener);
        using Activity trace = new Activity("diagnostics test").SetIdFormat(ActivityIdFormat.W3C).Start();

        PullRequestAccessException? exception = await Assert.That(() => connection.PullRequests
            .ListActiveAsync("https://github.com/provider-url-secret/repo.git", cancellationToken)).ThrowsExactly<PullRequestAccessException>();

        await Assert.That(exception!.InnerException).IsNull();
        Activity operation = await Assert.That(recorded.Where(activity => activity.TraceId == trace.TraceId)).HasSingleItem();
        await Assert.That(operation.Status).IsEqualTo(ActivityStatusCode.Error);
        await Assert.That(operation.GetTagItem("http.route")).IsEqualTo("repos/{owner}/{repo}/pulls");
        await Assert.That(operation.GetTagItem("epic.failure.kind")).IsEqualTo(kind);
        await Assert.That(operation.GetTagItem("epic.error.http_request_error")).IsEqualTo(requestError);
        await Assert.That(operation.GetTagItem("epic.error.socket_error")).IsEqualTo(socketError);
        if (path is not null)
        {
            await Assert.That(operation.GetTagItem("epic.error.json_path")).IsEqualTo(path);
        }

        string facts = operation.DisplayName + string.Join(" ", operation.TagObjects.Select(tag => Convert.ToString(tag.Value, CultureInfo.InvariantCulture)));
        foreach (string secret in new[] { sentinel, "test-secret", "provider-url-secret" })
        {
            await Assert.That(facts).DoesNotContain(secret, StringComparison.Ordinal);
        }
    }

    private static HttpResponseMessage Response(HttpStatusCode status, string body) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    [Test]
    public async Task ListAsync_TransportFailureAfterAnHttpResponse_ClearsTheEarlierStatus(CancellationToken cancellationToken)
    {
        using HttpResponseMessage retry = Response(HttpStatusCode.ServiceUnavailable, "{}");
        retry.Headers.RetryAfter = new(TimeSpan.Zero);
        int attempts = 0;
        using var api = new GitHubTestApi
        {
            SendResponse = _ => Interlocked.Increment(ref attempts) == 1
                ? Task.FromResult(retry)
                : Task.FromException<HttpResponseMessage>(new HttpRequestException(HttpRequestError.ConnectionError, "Connection closed"))
        };
        using GitHubTestConnection connection = api.Connect();
        var recorded = new ConcurrentQueue<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == GitHubConnector.ActivitySourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStopped = recorded.Enqueue
        };
        ActivitySource.AddActivityListener(listener);
        using Activity trace = new Activity("Retry diagnostics test").SetIdFormat(ActivityIdFormat.W3C).Start();

        await Assert.That(() => connection.PullRequests.ListActiveAsync("https://github.com/team/repo.git", cancellationToken))
            .ThrowsExactly<PullRequestAccessException>();

        Activity operation = await Assert.That(recorded.Where(activity => activity.TraceId == trace.TraceId)).HasSingleItem();
        await Assert.That(attempts).IsGreaterThan(1);
        await Assert.That(operation.GetTagItem("http.response.status_code")).IsNull();
        await Assert.That(operation.GetTagItem("epic.error.http_request_error")).IsEqualTo("ConnectionError");
    }
}
