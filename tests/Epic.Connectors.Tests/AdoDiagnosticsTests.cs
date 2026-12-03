using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using Epic.Connectors.Ado;
using Epic.Reviews.Contracts.Comments;
using Epic.Reviews.Contracts.PullRequests;

namespace Epic.Connectors.Tests;

/// <summary>
/// Pins what the Azure DevOps connector reports about an operation, now that a failure carries no cause.
/// </summary>
[Property("Requirement", "ado-pull-request-adapters")]
public sealed class AdoDiagnosticsTests : IDisposable
{
    private readonly AdoTestApi _api = new();
    private IPullRequestQueryService Sut => _api.CreateQueries();
    public void Dispose() => _api.Dispose();

    /// <summary>
    /// Reports a failed read with its operation, failure kind, status code and the type of its cause, and with
    /// nothing of the provider's text.
    /// </summary>
    [Test]
    public async Task Diagnostics_ReportAFailedOperationWithoutProviderText()
    {
        // Arrange
        var reported = new ConcurrentQueue<Activity>();
        using ActivityListener listener = Listen(reported);
        using Activity trace = new Activity("test").Start();
        _api.Git.Failure = new HttpRequestException("test-token", null, HttpStatusCode.ServiceUnavailable);

        // Act
        Func<Task> act = () =>
            Sut.GetAsync(AdoTestApi.Origin, AdoTestApi.Identity, CancellationToken.None);

        // Assert
        await Assert.That(act).ThrowsExactly<PullRequestAccessException>();

        Activity operation = await Assert.That(reported.Where(activity => activity.TraceId == trace.TraceId)).HasSingleItem();
        await Assert.That(operation.DisplayName).IsEqualTo("GetAsync");
        await Assert.That(operation.GetTagItem("epic.operation")).IsEqualTo("GetAsync");
        await Assert.That(operation.Status).IsEqualTo(ActivityStatusCode.Error);
        await Assert.That(operation.GetTagItem("epic.failure.kind")).IsEqualTo("Unavailable");
        await Assert.That(operation.GetTagItem("error.type")).IsEqualTo("System.Net.Http.HttpRequestException");
        await Assert.That(operation.GetTagItem("http.response.status_code")).IsEqualTo(503);
        foreach (KeyValuePair<string, object?> tag in operation.TagObjects)
        {
            await Assert.That(Convert.ToString(tag.Value, CultureInfo.InvariantCulture) ?? string.Empty).DoesNotContain("test-token", StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// Reports a refusal that happens before the provider is reached with its failure kind and no cause.
    /// </summary>
    [Test]
    public async Task Diagnostics_ReportMissingCredentialsWithoutACause()
    {
        // Arrange
        var reported = new ConcurrentQueue<Activity>();
        using ActivityListener listener = Listen(reported);
        using Activity trace = new Activity("test").Start();
        _api.Token = null;

        // Act
        Func<Task> act = () =>
            _api.CreateComments().PostAsync(AdoTestApi.Origin, AdoTestApi.Identity, "Body", null, CancellationToken.None);

        // Assert
        await Assert.That(act).ThrowsExactly<PullRequestAccessException>();

        Activity operation = await Assert.That(reported.Where(activity => activity.TraceId == trace.TraceId)).HasSingleItem();
        await Assert.That(operation.DisplayName).IsEqualTo("PostAsync");
        await Assert.That(operation.GetTagItem("epic.failure.kind")).IsEqualTo("MissingCredentials");
        await Assert.That(operation.GetTagItem("error.type")).IsNull();
    }

    /// <summary>
    /// Reports a successful operation without an error.
    /// </summary>
    [Test]
    public async Task Diagnostics_ReportASuccessfulOperationWithoutAnError()
    {
        // Arrange
        var reported = new ConcurrentQueue<Activity>();
        using ActivityListener listener = Listen(reported);
        using Activity trace = new Activity("test").Start();

        await Sut.ListActiveAsync(AdoTestApi.Origin, CancellationToken.None);

        // Act
        IEnumerable<Activity> actual = reported.Where(activity => activity.TraceId == trace.TraceId);

        // Assert
        Activity operation = await Assert.That(actual).HasSingleItem();
        await Assert.That(operation.DisplayName).IsEqualTo("ListActiveAsync");
        await Assert.That(operation.Status).IsEqualTo(ActivityStatusCode.Unset);
        await Assert.That(operation.GetTagItem("epic.failure.kind")).IsNull();
    }

    /// <summary>
    /// Listens to the connector's source only. Other tests report to it at the same time, so each test keeps
    /// the activities of its own trace.
    /// </summary>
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
}
