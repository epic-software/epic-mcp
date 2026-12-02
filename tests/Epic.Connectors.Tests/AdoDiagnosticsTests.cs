using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using Epic.Connectors.Ado;
using Epic.Reviews.Contracts.Comments;
using Epic.Reviews.Contracts.PullRequests;
using Xunit;

namespace Epic.Connectors.Tests;

/// <summary>
/// Pins what the Azure DevOps connector reports about an operation, now that a failure carries no cause.
/// </summary>
[Trait("Requirement", "ado-pull-request-adapters")]
public sealed class AdoDiagnosticsTests
{
    /// <summary>
    /// Reports a failed read with its operation, failure kind, status code and the type of its cause, and with
    /// nothing of the provider's text.
    /// </summary>
    [Fact]
    public async Task Diagnostics_ReportAFailedOperationWithoutProviderText()
    {
        var reported = new ConcurrentQueue<Activity>();
        using ActivityListener listener = Listen(reported);
        using Activity trace = new Activity("test").Start();
        using var api = new AdoTestApi();
        api.Git.Failure = new HttpRequestException("test-token", null, HttpStatusCode.ServiceUnavailable);

        await Assert.ThrowsAsync<PullRequestAccessException>(() =>
            api.CreateQueries().GetAsync(AdoTestApi.Origin, AdoTestApi.Identity, CancellationToken.None));

        Activity operation = Assert.Single(reported, activity => activity.TraceId == trace.TraceId);
        Assert.Equal("GetAsync", operation.DisplayName);
        Assert.Equal("GetAsync", operation.GetTagItem("epic.operation"));
        Assert.Equal(ActivityStatusCode.Error, operation.Status);
        Assert.Equal("Unavailable", operation.GetTagItem("epic.failure.kind"));
        Assert.Equal("System.Net.Http.HttpRequestException", operation.GetTagItem("error.type"));
        Assert.Equal(503, operation.GetTagItem("http.response.status_code"));
        Assert.All(operation.TagObjects, tag => Assert.DoesNotContain(
            "test-token", Convert.ToString(tag.Value, CultureInfo.InvariantCulture) ?? string.Empty, StringComparison.Ordinal));
    }

    /// <summary>
    /// Reports a refusal that happens before the provider is reached with its failure kind and no cause.
    /// </summary>
    [Fact]
    public async Task Diagnostics_ReportMissingCredentialsWithoutACause()
    {
        var reported = new ConcurrentQueue<Activity>();
        using ActivityListener listener = Listen(reported);
        using Activity trace = new Activity("test").Start();
        using var api = new AdoTestApi { Token = null };

        await Assert.ThrowsAsync<PullRequestAccessException>(() =>
            api.CreateComments().PostAsync(AdoTestApi.Origin, AdoTestApi.Identity, "Body", null, CancellationToken.None));

        Activity operation = Assert.Single(reported, activity => activity.TraceId == trace.TraceId);
        Assert.Equal("PostAsync", operation.DisplayName);
        Assert.Equal("MissingCredentials", operation.GetTagItem("epic.failure.kind"));
        Assert.Null(operation.GetTagItem("error.type"));
    }

    /// <summary>
    /// Reports a successful operation without an error.
    /// </summary>
    [Fact]
    public async Task Diagnostics_ReportASuccessfulOperationWithoutAnError()
    {
        var reported = new ConcurrentQueue<Activity>();
        using ActivityListener listener = Listen(reported);
        using Activity trace = new Activity("test").Start();
        using var api = new AdoTestApi();

        await api.CreateQueries().ListActiveAsync(AdoTestApi.Origin, CancellationToken.None);

        Activity operation = Assert.Single(reported, activity => activity.TraceId == trace.TraceId);
        Assert.Equal("ListActiveAsync", operation.DisplayName);
        Assert.Equal(ActivityStatusCode.Unset, operation.Status);
        Assert.Null(operation.GetTagItem("epic.failure.kind"));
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
