using System.Net;
using Epic.Connectors.Ado;
using Epic.Connectors.Ado.Rest.Addresses;
using Epic.Connectors.Ado.Transport;
using Epic.Providers.Http;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Workspace.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Microsoft.TeamFoundation.SourceControl.WebApi;
using Microsoft.VisualStudio.Services.WebApi;

namespace Epic.Connectors.Tests;

/// <summary>
/// Exercises the SDK over the shared Azure DevOps pipeline with controlled HTTP responses.
/// </summary>
[Property("Requirement", "provider-ado-connection-reuse")]
public sealed class AdoTransportTests
{
    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;
    private static readonly Uri s_endpoint = new("https://dev.azure.com/northwind");
    private static readonly Uri s_probe = new("https://dev.azure.com/northwind/_apis/probe");

    [Test, Property("Requirement", "provider-credential-grants")]
    public async Task WorkspaceRead_RefusesAHostCredentialBeforeSending()
    {
        using var endpoint = new ProviderResilienceTests.ScriptedEndpoint((_, _, _) =>
            Task.FromResult(ProviderResilienceTests.Response(HttpStatusCode.OK)));
        using var transport = new AdoTransport(endpoint, TimeProvider.System);
        var credential = new ProviderCredential("AzureDevOps", ProviderGrant.Host, "synthetic-token");

        await Assert.That(() => transport.ReadAsync(s_endpoint, s_probe, "/probe", "application/json", credential, TimeSpan.FromSeconds(10),
            (response, _) => Task.FromResult(response.StatusCode), Cancellation)).ThrowsExactly<InvalidOperationException>();

        await Assert.That(endpoint.Attempts).IsEqualTo(0);
    }

    [Test, Property("Requirement", "provider-credential-grants")]
    [Arguments("https://dev.azure.com/contoso/_apis/probe")]
    [Arguments("https://example.test/northwind/_apis/probe")]
    public async Task WorkspaceRead_RefusesAnAddressOutsideTheOrganizationBeforeSending(string address)
    {
        using var endpoint = new ProviderResilienceTests.ScriptedEndpoint((_, _, _) =>
            Task.FromResult(ProviderResilienceTests.Response(HttpStatusCode.OK)));
        using var transport = new AdoTransport(endpoint, TimeProvider.System);
        var credential = new ProviderCredential("AzureDevOps", ProviderGrant.Workspace, "synthetic-token");

        await Assert.That(() => transport.ReadAsync(s_endpoint, new Uri(address), "/probe", "application/json", credential, TimeSpan.FromSeconds(10),
            (response, _) => Task.FromResult(response.StatusCode), Cancellation)).ThrowsExactly<InvalidOperationException>();

        await Assert.That(endpoint.Attempts).IsEqualTo(0);
    }

    [Test]
    public async Task Cache_SharesParallelFirstUseAndRotatesOnlyTheOldConnection()
    {
        using var endpoint = new ProviderResilienceTests.ScriptedEndpoint((_, _, _) =>
            Task.FromResult(ProviderResilienceTests.Response(HttpStatusCode.OK)));
        using var sut = new AdoTransport(endpoint, TimeProvider.System);
        AdoOrganizationUrl.TryCreate(s_endpoint, out AdoOrganizationUrl? organization);
        var original = new ProviderCredential("AzureDevOps", ProviderGrant.Host, "original-pat");
        var rotated = new ProviderCredential("AzureDevOps", ProviderGrant.Host, "rotated-pat");
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<VssConnection>[] callers = Enumerable.Range(0, 8).Select(_ => Task.Run(async () =>
        {
            await start.Task.WaitAsync(Cancellation);
            return await sut.RunAsync(scope =>
            {
                using var lease = (AdoConnection)sut.Open(organization!, () => original, scope);
                return Task.FromResult(lease.SdkConnection);
            }, Cancellation);
        }, Cancellation)).ToArray();
        start.SetResult();
        VssConnection[] connections = await Task.WhenAll(callers);

        foreach (VssConnection connection in connections)
        {
            await Assert.That(connection).IsSameReferenceAs(connections[0]);
        }
        VssConnection current = await sut.RunAsync(scope =>
        {
            using var lease = (AdoConnection)sut.Open(organization!, () => rotated, scope);
            return Task.FromResult(lease.SdkConnection);
        }, Cancellation);

        await Assert.That(ReferenceEquals(current, connections[0])).IsFalse();
        await Assert.That(() => connections[0].ConnectAsync(Cancellation)).ThrowsExactly<ObjectDisposedException>();
        HttpStatusCode status = await sut.ReadAsync(s_endpoint, s_probe, "/probe", "application/json", new("AzureDevOps", ProviderGrant.Workspace, "rotated-pat"),
            TimeSpan.FromSeconds(10), (response, _) => Task.FromResult(response.StatusCode), Cancellation);
        await Assert.That(status).IsEqualTo(HttpStatusCode.OK);
        await Assert.That(endpoint.Attempts).IsEqualTo(1);
        sut.Dispose();
        await Assert.That(() => current.ConnectAsync(Cancellation)).ThrowsExactly<ObjectDisposedException>();
    }

    [Test]
    public async Task Cache_RevivesAnActiveLeaseDuringRotationAndHonorsEndpointChanges()
    {
        using var endpoint = new ProviderResilienceTests.ScriptedEndpoint((_, _, _) =>
            Task.FromResult(ProviderResilienceTests.Response(HttpStatusCode.ServiceUnavailable)));
        using var sut = new AdoTransport(endpoint, TimeProvider.System);
        AdoOrganizationUrl.TryCreate(new Uri("https://northwind.visualstudio.com/"), out AdoOrganizationUrl? legacy);
        AdoOrganizationUrl.TryCreate(new Uri("https://dev.azure.com//northwind/"), out AdoOrganizationUrl? modern);
        var original = new ProviderCredential("AzureDevOps", ProviderGrant.Host, "original-pat");
        ProviderCredential current = original;

        await sut.RunAsync(async scope =>
        {
            using var first = (AdoConnection)sut.Open(legacy!, () => current, scope);
            current = new("AzureDevOps", ProviderGrant.Host, "rotated-pat");
            using var rotated = (AdoConnection)sut.Open(legacy!, () => current, scope);
            current = original;
            using var restored = (AdoConnection)sut.Open(legacy!, () => current, scope);

            await Assert.That(restored.SdkConnection).IsSameReferenceAs(first.SdkConnection);
            using var changed = (AdoConnection)sut.Open(modern!, () => current, scope);
            await Assert.That(changed.SdkConnection.Uri).IsEqualTo(s_endpoint);
            await Assert.That(changed.SdkConnection).IsNotSameReferenceAs(restored.SdkConnection);
            return true;
        }, Cancellation);
    }

    [Test]
    public async Task Cache_KeepsAConnectionForEachHostFormOfAnOrganization()
    {
        using var endpoint = new ProviderResilienceTests.ScriptedEndpoint((_, _, _) =>
            Task.FromResult(ProviderResilienceTests.Response(HttpStatusCode.OK)));
        using var sut = new AdoTransport(endpoint, TimeProvider.System);
        AdoOrganizationUrl.TryCreate(new Uri("https://northwind.visualstudio.com/"), out AdoOrganizationUrl? legacy);
        AdoOrganizationUrl.TryCreate(s_endpoint, out AdoOrganizationUrl? modern);
        var credential = new ProviderCredential("AzureDevOps", ProviderGrant.Host, "synthetic-token");

        VssConnection Lease(AdoOrganizationUrl organization, AdoTransport.SdkOperation scope)
        {
            using var lease = (AdoConnection)sut.Open(organization, () => credential, scope);
            return lease.SdkConnection;
        }

        await sut.RunAsync(async scope =>
        {
            VssConnection first = Lease(legacy!, scope);
            VssConnection other = Lease(modern!, scope);

            await Assert.That(other).IsNotSameReferenceAs(first);
            await Assert.That(Lease(legacy!, scope)).IsSameReferenceAs(first);
            await Assert.That(Lease(modern!, scope)).IsSameReferenceAs(other);
            return true;
        }, Cancellation);
    }

    [Test]
    public async Task Cache_RetiresEveryConnectionThatUsesThePreviousHostCredential()
    {
        using var endpoint = new ProviderResilienceTests.ScriptedEndpoint((_, _, _) =>
            Task.FromResult(ProviderResilienceTests.Response(HttpStatusCode.OK)));
        using var sut = new AdoTransport(endpoint, TimeProvider.System);
        AdoOrganizationUrl.TryCreate(new Uri("https://northwind.visualstudio.com/"), out AdoOrganizationUrl? legacy);
        AdoOrganizationUrl.TryCreate(s_endpoint, out AdoOrganizationUrl? modern);
        AdoOrganizationUrl.TryCreate(new Uri("https://dev.azure.com/contoso"), out AdoOrganizationUrl? neighbour);
        var original = new ProviderCredential("AzureDevOps", ProviderGrant.Host, "original-pat");
        var rotated = new ProviderCredential("AzureDevOps", ProviderGrant.Host, "rotated-pat");

        VssConnection Lease(AdoOrganizationUrl organization, ProviderCredential credential, AdoTransport.SdkOperation scope)
        {
            using var lease = (AdoConnection)sut.Open(organization, () => credential, scope);
            return lease.SdkConnection;
        }

        (VssConnection Legacy, VssConnection Modern, VssConnection Neighbour) before = await sut.RunAsync(scope =>
            Task.FromResult((Lease(legacy!, original, scope), Lease(modern!, original, scope), Lease(neighbour!, original, scope))),
            Cancellation);
        await sut.RunAsync(scope => Task.FromResult(Lease(modern!, rotated, scope)), Cancellation);

        await Assert.That(() => before.Legacy.ConnectAsync(Cancellation)).ThrowsExactly<ObjectDisposedException>();
        await Assert.That(() => before.Modern.ConnectAsync(Cancellation)).ThrowsExactly<ObjectDisposedException>();
        await Assert.That(() => before.Neighbour.ConnectAsync(Cancellation)).ThrowsExactly<ObjectDisposedException>();
        VssConnection replacement = await sut.RunAsync(scope => Task.FromResult(Lease(neighbour!, rotated, scope)), Cancellation);
        await Assert.That(replacement).IsNotSameReferenceAs(before.Neighbour);
    }

    [Test]
    public async Task Connector_RejectsTheWrongProvidersCredentialBeforeAnySdkRequest()
    {
        using var endpoint = new ProviderResilienceTests.ScriptedEndpoint((_, _, _) =>
            throw new InvalidOperationException("The refused credential reached the endpoint."));
        using var sut = new AdoTransport(endpoint, TimeProvider.System);
        var connector = AdoConnector.Create(_ => ValueTask.FromResult<Uri?>(s_endpoint), sut, new WrongProviderCredentials());

        PullRequestAccessException failure = (await Assert.That(() => connector.Repositories.ListAsync("Sales", Cancellation))
            .ThrowsExactly<PullRequestAccessException>())!;

        await Assert.That(failure.Kind).IsEqualTo(PullRequestFailureKind.MissingCredentials);
        await Assert.That(endpoint.Attempts).IsEqualTo(0);
    }

    [Test]
    public async Task SdkFileDiffPost_SurfacesThrottleAfterOneAttempt()
    {
        var clock = new FakeTimeProvider();
        int posts = 0;
        using var endpoint = new ProviderResilienceTests.ScriptedEndpoint((_, request, _) =>
        {
            if (request.Method == HttpMethod.Options)
            {
                return Task.FromResult(ProviderResilienceTests.Response(HttpStatusCode.OK, json: """
                    {"count":1,"value":[{"id":"c4c5a7e6-e9f3-4730-a92b-84baacff694b","area":"git","resourceName":"fileDiffs",
                      "routeTemplate":"{project}/_apis/git/repositories/{repositoryId}/diffs/files","resourceVersion":1,
                      "minVersion":"5.0","maxVersion":"7.2","releasedVersion":"0.0"}]}
                    """));
            }

            if (request.Method != HttpMethod.Post || request.RequestUri?.AbsolutePath.EndsWith("/diffs/files", StringComparison.Ordinal) != true)
            {
                throw new InvalidOperationException("The fixture expected the SDK file-diff POST.");
            }
            posts++;
            return Task.FromResult(ProviderResilienceTests.Response(HttpStatusCode.TooManyRequests, 0));
        });
        using ServiceProvider services = ProviderResilienceTests.Sut(false, clock, endpoint);
        AdoTransport sut = services.GetRequiredService<AdoTransport>();
        AdoOrganizationUrl.TryCreate(s_endpoint, out AdoOrganizationUrl? organization);
        using HttpMessageHandler handler = sut.CreateSdkHandler(organization!);
        using var client = new GitHttpClient(s_endpoint, handler, disposeHandler: false);

        AdoResponseFailure failure = (await Assert.That(() => sut.RunAsync(scope => client.GetFileDiffsAsync(
            new FileDiffsCriteria { BaseVersionCommit = "base", TargetVersionCommit = "head", FileDiffParams = [] },
            "Sales", "repo", cancellationToken: scope.Deadline.Token), Cancellation)).ThrowsExactly<AdoResponseFailure>())!;

        await Assert.That(failure.Status).IsEqualTo(HttpStatusCode.TooManyRequests);
        await Assert.That(posts).IsEqualTo(1);
    }

    [Test]
    public async Task SuccessfulCommitPage_CannotClearASiblingSdkThrottle()
    {
        using var endpoint = new ProviderResilienceTests.ScriptedEndpoint((_, request, _) => Task.FromResult(
            request.RequestUri!.AbsolutePath.EndsWith("/connectionData", StringComparison.OrdinalIgnoreCase)
                ? ProviderResilienceTests.Response(HttpStatusCode.TooManyRequests, 60)
                : ProviderResilienceTests.Response(HttpStatusCode.OK, json: """{"value":[]}""")));
        using var sut = new AdoTransport(endpoint, TimeProvider.System);
        AdoOrganizationUrl.TryCreate(s_endpoint, out AdoOrganizationUrl? organization);
        var credential = new ProviderCredential("AzureDevOps", ProviderGrant.Host, "synthetic-token");

        AdoResponseFailure failure = (await Assert.That(() => sut.RunAsync(async scope =>
        {
            using var lease = (AdoConnection)sut.Open(organization!, () => credential, scope);
            Task sdk = lease.SdkConnection.ConnectAsync(scope.Deadline.Token);
            Task commits = ((IAdoPullRequestCommitPages)lease).ReadCommitPageAsync("Sales", "repo", 42, null, scope.Deadline.Token);
            await Task.WhenAll(sdk, commits);
            return true;
        }, Cancellation)).ThrowsExactly<AdoResponseFailure>())!;

        await Assert.That(failure.Status).IsEqualTo(HttpStatusCode.TooManyRequests);
        await Assert.That(failure.RetryAfter).IsEqualTo(TimeSpan.FromSeconds(60));
        await Assert.That(endpoint.Attempts).IsEqualTo(2);
    }

    [Test]
    public async Task Sdk_UsesTheInjectedPipelineAndDoesNotOwnAnotherRetryLoop()
    {
        string? auth = null;
        string? agent = null;
        using var endpoint = new ProviderResilienceTests.ScriptedEndpoint((_, request, _) =>
        {
            auth = request.Headers.Authorization?.ToString();
            agent = request.Headers.UserAgent.ToString();
            return Task.FromResult(ProviderResilienceTests.Response(HttpStatusCode.ServiceUnavailable));
        });
        using var sut = new AdoTransport(endpoint, TimeProvider.System);
        AdoOrganizationUrl.TryCreate(s_endpoint, out AdoOrganizationUrl? organization);
        var credential = new ProviderCredential("AzureDevOps", ProviderGrant.Host, "synthetic-token");
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(Cancellation);
        cancellation.CancelAfter(TimeSpan.FromSeconds(3));

        AdoResponseFailure failure = (await Assert.That(() => sut.RunAsync(async scope =>
        {
            using var lease = (AdoConnection)sut.Open(organization!, () => credential, scope);
            await lease.SdkConnection.ConnectAsync(scope.Deadline.Token);
            return true;
        }, cancellation.Token)).ThrowsExactly<AdoResponseFailure>())!;

        await Assert.That(failure.Status).IsEqualTo(HttpStatusCode.ServiceUnavailable);
        await Assert.That(endpoint.Attempts).IsEqualTo(1);
        await Assert.That(auth).IsEqualTo("Basic " + Convert.ToBase64String(":synthetic-token"u8));
        await Assert.That(agent).Contains("VSServices");
    }

    [Test]
    public async Task SdkGet_UsesTheNamedPipelineForTheProviderWait()
    {
        var clock = new FakeTimeProvider();
        using var endpoint = new ProviderResilienceTests.ScriptedEndpoint((attempt, _, _) =>
            Task.FromResult(ProviderResilienceTests.Response(attempt == 1 ? HttpStatusCode.TooManyRequests : HttpStatusCode.ServiceUnavailable,
                attempt == 1 ? 3 : 60)));
        using ServiceProvider services = ProviderResilienceTests.Sut(false, clock, endpoint);
        AdoTransport sut = services.GetRequiredService<AdoTransport>();
        AdoOrganizationUrl.TryCreate(s_endpoint, out AdoOrganizationUrl? organization);
        ProviderCredential credential = services.GetRequiredService<IProviderCredentials>().ForHost("AzureDevOps");

        Task<bool> pending = sut.RunAsync(async scope =>
        {
            using var lease = (AdoConnection)sut.Open(organization!, () => credential, scope);
            await lease.SdkConnection.ConnectAsync(scope.Deadline.Token);
            return true;
        }, Cancellation);

        await Assert.That(endpoint.Attempts).IsEqualTo(1);
        clock.Advance(TimeSpan.FromSeconds(3));
        AdoResponseFailure failure = (await Assert.That(() => pending.WaitAsync(TimeSpan.FromSeconds(5), Cancellation))
            .ThrowsExactly<AdoResponseFailure>())!;
        await Assert.That(failure.Status).IsEqualTo(HttpStatusCode.ServiceUnavailable);
        await Assert.That(failure.RetryAfter).IsEqualTo(TimeSpan.FromSeconds(60));
        await Assert.That(endpoint.Attempts).IsEqualTo(2);
    }

    private sealed class WrongProviderCredentials : IProviderCredentials
    {
        public ProviderCredential ForHost(string provider) => new("GitHub", ProviderGrant.Host, "synthetic-token");
        public ProviderCredential ForConnection(WorkspaceProviderConnection connection) => throw new NotSupportedException();
        public bool IsConfigured(string provider) => true;
    }
}
