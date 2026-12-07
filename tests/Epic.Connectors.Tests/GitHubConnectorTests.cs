using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Reflection;
using Epic.Connectors.GitHub;
using Epic.Connectors.GitHub.Transport;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Testing;
using Epic.Workspace.Contracts;

namespace Epic.Connectors.Tests;

/// <summary>
/// Pins how the GitHub connector is put together: its public surface, its arguments and the clock it is given.
/// </summary>
[Property("Requirement", "github-pull-requests")]
public sealed class GitHubConnectorTests : IDisposable
{
    private const string Origin = "https://github.com/team/repo.git";
    private readonly GitHubTestApi _api = new();
    private GitHubTestConnection Sut => _api.Connect();

    public void Dispose() => _api.Dispose();

    [Test, Property("Requirement", "provider-credential-grants")]
    public async Task WorkspaceRead_RefusesAHostCredentialBeforeSending(CancellationToken cancellationToken)
    {
        using var transport = new GitHubTransport(_api, TimeProvider.System);
        var credential = new ProviderCredential("GitHub", ProviderGrant.Host, "synthetic-token");

        await Assert.That(() => transport.ReadAsync(new Uri("https://api.github.com/probe"), "/probe", "application/json",
            credential, TimeSpan.FromSeconds(10), (response, _) => Task.FromResult(response.StatusCode), cancellationToken))
            .ThrowsExactly<InvalidOperationException>();

        await Assert.That(_api.Requests).IsEmpty();
    }

    [Test, Property("Requirement", "provider-credential-grants")]
    [Arguments("https://example.test/probe")]
    [Arguments("http://api.github.com/probe")]
    [Arguments("https://api.github.com:8443/probe")]
    public async Task WorkspaceRead_RefusesAnAddressOutsideTheApiOriginBeforeSending(string address, CancellationToken cancellationToken)
    {
        using var transport = new GitHubTransport(_api, TimeProvider.System);
        var credential = new ProviderCredential("GitHub", ProviderGrant.Workspace, "synthetic-token");

        PullRequestAccessException failure = (await Assert.That(() => transport.ReadAsync(new Uri(address),
            "/probe", "application/json", credential, TimeSpan.FromSeconds(10),
            (response, _) => Task.FromResult(response.StatusCode), cancellationToken)).ThrowsExactly<PullRequestAccessException>())!;

        await Assert.That(failure.Kind).IsEqualTo(PullRequestFailureKind.InvalidResponse);
        await Assert.That(_api.Requests).IsEmpty();
    }

    [Test, Property("Requirement", "provider-credential-grants")]
    [Arguments("https://user@api.github.com/probe")]
    [Arguments("https://api.github.com/probe#part")]
    public async Task WorkspaceRead_RefusesAnAddressWithUserInformationOrAFragmentBeforeSending(string address, CancellationToken cancellationToken)
    {
        using var transport = new GitHubTransport(_api, TimeProvider.System);
        var credential = new ProviderCredential("GitHub", ProviderGrant.Workspace, "synthetic-token");

        PullRequestAccessException failure = (await Assert.That(() => transport.ReadAsync(new Uri(address),
            "/probe", "application/json", credential, TimeSpan.FromSeconds(10),
            (response, _) => Task.FromResult(response.StatusCode), cancellationToken)).ThrowsExactly<PullRequestAccessException>())!;

        await Assert.That(failure.Kind).IsEqualTo(PullRequestFailureKind.InvalidResponse);
        await Assert.That(_api.Requests).IsEmpty();
    }

    /// <summary>
    /// Keeps the connector surface limited to its composition entry point and shared route and transport types.
    /// </summary>
    [Test]
    public async Task Connector_ExposesItsServiceAndTransportBoundary()
    {
        // Arrange
        Assembly connector = typeof(GitHubConnector).Assembly;

        // Act
        IOrderedEnumerable<Type> actual = connector.GetExportedTypes().OrderBy(type => type.Name, StringComparer.Ordinal);

        // Assert
        await Assert.That(actual).IsEquivalentTo(new[] { typeof(GitHubConnector), typeof(GitHubRepositoryAddress), typeof(GitHubRoute), typeof(GitHubRoutes), typeof(GitHubTransport) }, CollectionOrdering.Matching);
        await Assert.That(typeof(GitHubConnector).GetConstructors()).IsEmpty();
        await Assert.That(typeof(GitHubRepositoryAddress).GetConstructors()).IsEmpty();
        foreach (AssemblyName reference in connector.GetReferencedAssemblies())
        {
            await Assert.That(reference.Name == "Epic.Providers.Http" || reference.Name!.StartsWith("System.", StringComparison.Ordinal)
                || reference.Name.EndsWith(".Contracts", StringComparison.Ordinal)).IsTrue().Because($"The connector references {reference.Name}.");
        }
    }

    /// <summary>
    /// Refuses a missing client, a missing token reader and an empty instruction when the connector is built.
    /// </summary>
    [Test]
    public async Task Connector_RejectsMissingArgumentsWhenItIsBuilt()
    {
        // Arrange
        using SocketsHttpHandler handler = GitHubTransport.CreatePrimaryHandler();
        using var transport = new GitHubTransport(handler, TimeProvider.System);
        var credential = new FixedProviderCredentials(() => "token");

        // Act
        Func<GitHubConnector> act = () => GitHubConnector.Create(null!, credential);

        // Assert
        await Assert.That(act).ThrowsExactly<ArgumentNullException>();
        await Assert.That(() => GitHubConnector.Create(transport, null!)).ThrowsExactly<ArgumentNullException>();
        await Assert.That(() => GitHubConnector.Create(transport, credential, " ")).ThrowsExactly<ArgumentException>();
    }

    /// <summary>
    /// Stamps list, preview and detail observations with the clock the connector was given.
    /// </summary>
    [Test]
    public async Task Connector_StampsObservationsWithItsClock()
    {
        // Arrange
        var now = new DateTimeOffset(2026, 11, 15, 9, 30, 0, TimeSpan.Zero);
        _api.Respond = (path, body) => path.Contains("/pulls?state=open", StringComparison.Ordinal)
                ? new[] { GitHubTestApi.Pull() }
                : GitHubTestApi.Detail(path, body);
        using GitHubTestConnection connection = _api.Connect(clock: new FixedClock(now));

        IReadOnlyList<PullRequestPreviewDto> listed = await connection.PullRequests.ListActiveAsync(Origin, CancellationToken.None);
        PullRequestPreviewDto preview = await connection.PullRequests.GetAsync(Origin, GitHubTestApi.Identity(), CancellationToken.None);
        PullRequestDetailsDto detail =
            await connection.PullRequests.GetDetailsAsync(Origin, GitHubTestApi.Identity(), CancellationToken.None);

        // Act
        DateTimeOffset actual = (listed.Single()).Observation.ObservedAtUtc;

        // Assert
        await Assert.That(actual).IsEqualTo(now);
        await Assert.That(preview.Observation.ObservedAtUtc).IsEqualTo(now);
        await Assert.That(detail.Observation.ObservedAtUtc).IsEqualTo(now);
    }

    /// <summary>
    /// Builds a handler that refuses redirects and cookies, decompresses responses and renews its connections.
    /// </summary>
    [Test]
    public async Task Connector_CreatesAHandlerWithItsHttpRequirements()
    {
        // Arrange

        // Act
        using SocketsHttpHandler handler = GitHubTransport.CreatePrimaryHandler();

        // Assert
        await Assert.That(handler.AllowAutoRedirect).IsFalse();
        await Assert.That(handler.UseCookies).IsFalse();
        await Assert.That(handler.AutomaticDecompression).IsEqualTo(DecompressionMethods.All);
        await Assert.That(handler.ConnectTimeout).IsNotEqualTo(Timeout.InfiniteTimeSpan);
        await Assert.That(handler.PooledConnectionLifetime).IsNotEqualTo(Timeout.InfiniteTimeSpan);
    }

    /// <summary>
    /// Reports a refused operation to the activity source with its method, route template, status code and
    /// failure kind, and with nothing that names the repository or repeats the provider.
    /// </summary>
    [Test]
    public async Task Connector_ReportsARefusedOperationWithoutAddressesOrProviderText()
    {
        // Arrange
        var reported = new ConcurrentQueue<Activity>();
        using ActivityListener listener = Listen(reported);
        using Activity trace = new Activity("test").Start();
        _api.Status = HttpStatusCode.Unauthorized;
        _api.Respond = (_, _) => new { message = "private test-secret" };
        using GitHubTestConnection connection = Sut;

        // Act
        Func<Task> act = () => connection.PullRequests.ListActiveAsync(Origin, CancellationToken.None);

        // Assert
        await Assert.That(act).ThrowsExactly<PullRequestAccessException>();

        Activity operation = await Assert.That(reported.Where(activity => activity.TraceId == trace.TraceId)).HasSingleItem();
        await Assert.That(operation.DisplayName).IsEqualTo("GET repos/{owner}/{repo}/pulls");
        await Assert.That(operation.Status).IsEqualTo(ActivityStatusCode.Error);
        await Assert.That(operation.GetTagItem("http.request.method")).IsEqualTo("GET");
        await Assert.That(operation.GetTagItem("http.route")).IsEqualTo("repos/{owner}/{repo}/pulls");
        await Assert.That(operation.GetTagItem("http.response.status_code")).IsEqualTo(401);
        await Assert.That(operation.GetTagItem("epic.failure.kind")).IsEqualTo("Authentication");
        await AssertNoAddressOrSecret(operation);
    }

    [Test]
    [Arguments(null)]
    [Arguments("tökén")]
    public async Task Connector_RecordsCredentialAdmissionFailuresBeforeAnySend(string? token)
    {
        var reported = new ConcurrentQueue<Activity>();
        using ActivityListener listener = Listen(reported);
        using Activity trace = new Activity("test-admission").SetIdFormat(ActivityIdFormat.W3C).Start();
        using GitHubTestConnection connection = _api.Connect(() => token);

        PullRequestAccessException failure = (await Assert.That(() =>
            connection.PullRequests.ListActiveAsync(Origin, CancellationToken.None)).ThrowsExactly<PullRequestAccessException>())!;

        Activity operation = await Assert.That(reported.Where(activity => activity.TraceId == trace.TraceId)).HasSingleItem();
        await Assert.That(operation.GetTagItem("epic.failure.kind")).IsEqualTo("MissingCredentials");
        await Assert.That(failure.Kind).IsEqualTo(PullRequestFailureKind.MissingCredentials);
        await Assert.That(_api.Requests).IsEmpty();
    }

    /// <summary>
    /// Reports a lost connection with the type of its cause and the number of repeats, never with its message.
    /// </summary>
    [Test]
    public async Task Connector_ReportsTheCauseAndTheRepeatsOfALostConnection()
    {
        // Arrange
        var reported = new ConcurrentQueue<Activity>();
        using ActivityListener listener = Listen(reported);
        using Activity trace = new Activity("test").Start();
        _api.Respond = (_, _) => throw new HttpRequestException("private test-secret");
        using GitHubTestConnection connection = Sut;

        // Act
        Func<Task> act = () => connection.PullRequests.ListActiveAsync(Origin, CancellationToken.None);

        // Assert
        await Assert.That(act).ThrowsExactly<PullRequestAccessException>();

        Activity operation = await Assert.That(reported.Where(activity => activity.TraceId == trace.TraceId)).HasSingleItem();
        await Assert.That(operation.GetTagItem("error.type")).IsEqualTo("System.Net.Http.HttpRequestException");
        await Assert.That(operation.GetTagItem("http.request.resend_count")).IsEqualTo(2);
        await Assert.That(operation.GetTagItem("epic.failure.kind")).IsEqualTo("Unavailable");
        await Assert.That(operation.GetTagItem("http.response.status_code")).IsNull();
        await AssertNoAddressOrSecret(operation);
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

    private static async Task AssertNoAddressOrSecret(Activity operation)
    {
        foreach (KeyValuePair<string, object?> tag in operation.TagObjects)
        {
            string text = Convert.ToString(tag.Value, CultureInfo.InvariantCulture) ?? string.Empty;
            await Assert.That(text).DoesNotContain("team", StringComparison.OrdinalIgnoreCase);
            await Assert.That(text).DoesNotContain("test-secret", StringComparison.Ordinal);
        }
        await Assert.That(operation.DisplayName).DoesNotContain("team", StringComparison.OrdinalIgnoreCase);
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
