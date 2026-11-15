using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Reflection;
using Epic.Connectors.GitHub;
using Epic.Reviews.Contracts.PullRequests;
using Xunit;

namespace Epic.Connectors.Tests;

/// <summary>
/// Pins how the GitHub connector is put together: its public surface, its arguments and the clock it is given.
/// </summary>
[Trait("Requirement", "github-pull-requests")]
public sealed class GitHubConnectorTests
{
    private const string Origin = "https://github.com/team/repo.git";

    /// <summary>
    /// Exposes the entry point and the repository address and nothing else, with no public constructor on
    /// either, and depends on the platform and on Epic contracts only.
    /// </summary>
    [Fact]
    public void Connector_ExposesOnlyTheEntryPointAndTheRepositoryAddress()
    {
        Assembly connector = typeof(GitHubConnector).Assembly;

        Assert.Equal(new[] { typeof(GitHubConnector), typeof(GitHubRepositoryAddress) },
            connector.GetExportedTypes().OrderBy(type => type.Name, StringComparer.Ordinal));
        Assert.Empty(typeof(GitHubConnector).GetConstructors());
        Assert.Empty(typeof(GitHubRepositoryAddress).GetConstructors());
        Assert.All(connector.GetReferencedAssemblies(), reference => Assert.True(
            reference.Name!.StartsWith("System.", StringComparison.Ordinal) || reference.Name.EndsWith(".Contracts", StringComparison.Ordinal),
            $"The connector references {reference.Name}."));
    }

    /// <summary>
    /// Refuses a missing client, a missing token reader and an empty instruction when the connector is built.
    /// </summary>
    [Fact]
    public void Connector_RejectsMissingArgumentsWhenItIsBuilt()
    {
        using var http = new HttpClient();

        Assert.Throws<ArgumentNullException>(() => GitHubConnector.Create(null!, () => "token"));
        Assert.Throws<ArgumentNullException>(() => GitHubConnector.Create(http, null!));
        Assert.Throws<ArgumentException>(() => GitHubConnector.Create(http, () => "token", " "));
    }

    /// <summary>
    /// Stamps list, preview and detail observations with the clock the connector was given.
    /// </summary>
    [Fact]
    public async Task Connector_StampsObservationsWithItsClock()
    {
        var now = new DateTimeOffset(2026, 11, 15, 9, 30, 0, TimeSpan.Zero);
        using var api = new GitHubTestApi
        {
            Respond = (path, body) => path.Contains("/pulls?state=open", StringComparison.Ordinal)
                ? new[] { GitHubTestApi.Pull() }
                : GitHubTestApi.Detail(path, body)
        };
        using GitHubTestConnection connection = api.Connect(clock: new FixedClock(now));

        IReadOnlyList<PullRequestPreviewDto> listed = await connection.PullRequests.ListActiveAsync(Origin, CancellationToken.None);
        PullRequestPreviewDto preview = await connection.PullRequests.GetAsync(Origin, GitHubTestApi.Identity(), CancellationToken.None);
        (PullRequestSnapshotDto Observation, PullRequestEvidenceDto Evidence) detail =
            await connection.PullRequests.GetDetailsAsync(Origin, GitHubTestApi.Identity(), CancellationToken.None);

        Assert.Equal(now, Assert.Single(listed).Observation.ObservedAtUtc);
        Assert.Equal(now, preview.Observation.ObservedAtUtc);
        Assert.Equal(now, detail.Observation.ObservedAtUtc);
    }

    /// <summary>
    /// Builds a handler that refuses redirects and cookies, decompresses responses and renews its connections.
    /// </summary>
    [Fact]
    public void Connector_CreatesAHandlerWithItsHttpRequirements()
    {
        using SocketsHttpHandler handler = GitHubConnector.CreateHttpHandler();

        Assert.False(handler.AllowAutoRedirect);
        Assert.False(handler.UseCookies);
        Assert.Equal(DecompressionMethods.All, handler.AutomaticDecompression);
        Assert.NotEqual(Timeout.InfiniteTimeSpan, handler.ConnectTimeout);
        Assert.NotEqual(Timeout.InfiniteTimeSpan, handler.PooledConnectionLifetime);
    }

    /// <summary>
    /// Reports a refused operation to the activity source with its method, route template, status code and
    /// failure kind, and with nothing that names the repository or repeats the provider.
    /// </summary>
    [Fact]
    public async Task Connector_ReportsARefusedOperationWithoutAddressesOrProviderText()
    {
        var reported = new ConcurrentQueue<Activity>();
        using ActivityListener listener = Listen(reported);
        using Activity trace = new Activity("test").Start();
        using var api = new GitHubTestApi { Status = HttpStatusCode.Unauthorized, Respond = (_, _) => new { message = "private test-secret" } };
        using GitHubTestConnection connection = api.Connect();

        await Assert.ThrowsAsync<PullRequestAccessException>(() => connection.PullRequests.ListActiveAsync(Origin, CancellationToken.None));

        Activity operation = Assert.Single(reported, activity => activity.TraceId == trace.TraceId);
        Assert.Equal("GET repos/{owner}/{repo}/pulls", operation.DisplayName);
        Assert.Equal(ActivityStatusCode.Error, operation.Status);
        Assert.Equal("GET", operation.GetTagItem("http.request.method"));
        Assert.Equal("repos/{owner}/{repo}/pulls", operation.GetTagItem("http.route"));
        Assert.Equal(401, operation.GetTagItem("http.response.status_code"));
        Assert.Equal("Authentication", operation.GetTagItem("epic.failure.kind"));
        AssertNoAddressOrSecret(operation);
    }

    /// <summary>
    /// Reports a lost connection with the type of its cause and the number of repeats, never with its message.
    /// </summary>
    [Fact]
    public async Task Connector_ReportsTheCauseAndTheRepeatsOfALostConnection()
    {
        var reported = new ConcurrentQueue<Activity>();
        using ActivityListener listener = Listen(reported);
        using Activity trace = new Activity("test").Start();
        using var api = new GitHubTestApi { Respond = (_, _) => throw new HttpRequestException("private test-secret") };
        using GitHubTestConnection connection = api.Connect();

        await Assert.ThrowsAsync<PullRequestAccessException>(() => connection.PullRequests.ListActiveAsync(Origin, CancellationToken.None));

        Activity operation = Assert.Single(reported, activity => activity.TraceId == trace.TraceId);
        Assert.Equal("System.Net.Http.HttpRequestException", operation.GetTagItem("error.type"));
        Assert.Equal(2, operation.GetTagItem("http.request.resend_count"));
        Assert.Equal("Unavailable", operation.GetTagItem("epic.failure.kind"));
        Assert.Null(operation.GetTagItem("http.response.status_code"));
        AssertNoAddressOrSecret(operation);
    }

    /// <summary>
    /// Listens to the connector's source only. Other tests report to it at the same time, so each test keeps
    /// the activities of its own trace.
    /// </summary>
    private static ActivityListener Listen(ConcurrentQueue<Activity> reported)
    {
        var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == GitHubConnector.ActivitySourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStopped = reported.Enqueue
        };
        ActivitySource.AddActivityListener(listener);
        return listener;
    }

    private static void AssertNoAddressOrSecret(Activity operation)
    {
        Assert.All(operation.TagObjects, tag =>
        {
            string text = Convert.ToString(tag.Value, CultureInfo.InvariantCulture) ?? string.Empty;
            Assert.DoesNotContain("team", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("test-secret", text, StringComparison.Ordinal);
        });
        Assert.DoesNotContain("team", operation.DisplayName, StringComparison.OrdinalIgnoreCase);
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
