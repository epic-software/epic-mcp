using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using Epic.Connectors.Ado;
using Epic.Connectors.Ado.Rest.Addresses;
using Epic.Connectors.Ado.Rest.Transport;
using Epic.Connectors.Ado.Transport;
using Epic.Providers.Http;
using Epic.Workspace.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace Epic.Connectors.Tests;

/// <summary>
/// Exercises the plain REST transport of Azure DevOps on its own, without the SDK transport in front of it, and
/// the two ways in which the SDK transport holds it.
/// </summary>
[Property("Requirement", "provider-access-ownership")]
public sealed class AdoRestTransportTests
{
    private static readonly Uri s_organization = new("https://dev.azure.com/northwind");
    private static readonly Uri s_probe = new("https://dev.azure.com/northwind/_apis/probe?api-version=7.1");

    /// <summary>
    /// Sends a read to the given address with the user agent of the connector, the asked media type and the
    /// token as the password of basic authentication.
    /// </summary>
    [Test]
    public async Task Read_SendsTheAddressTheUserAgentTheMediaTypeAndTheToken(CancellationToken cancellationToken)
    {
        // Arrange
        var sent = new List<(string Method, string Address, string Agent, string Accept, string? Authorization)>();
        using var endpoint = new ProviderResilienceTests.ScriptedEndpoint((_, request, _) =>
        {
            sent.Add((request.Method.Method, request.RequestUri!.AbsoluteUri, request.Headers.UserAgent.ToString(),
                request.Headers.Accept.ToString(), request.Headers.Authorization?.ToString()));
            return Task.FromResult(ProviderResilienceTests.Response(HttpStatusCode.Accepted));
        });
        using var sut = new AdoRestTransport(endpoint, TimeProvider.System);

        // Act
        HttpStatusCode status = await sut.ReadAsync(s_organization, s_probe, "/probe", "application/json", Workspace("synthetic-token"),
            TimeSpan.FromSeconds(10), Status, cancellationToken);

        // Assert
        await Assert.That(status).IsEqualTo(HttpStatusCode.Accepted);
        await Assert.That(sent).IsEquivalentTo(new (string, string, string, string, string?)[]
        {
            // The parameter is the Base64 text of ":synthetic-token".
            ("GET", "https://dev.azure.com/northwind/_apis/probe?api-version=7.1", "Epic.Connectors.Ado/1.0", "application/json",
                "Basic OnN5bnRoZXRpYy10b2tlbg==")
        }, CollectionOrdering.Matching);
    }

    /// <summary>
    /// Sends an anonymous workspace read without an authorization header.
    /// </summary>
    [Test]
    public async Task Read_WithAnAnonymousCredential_SendsNoAuthorization(CancellationToken cancellationToken)
    {
        // Arrange
        var authorizations = new List<string?>();
        using var endpoint = new ProviderResilienceTests.ScriptedEndpoint((_, request, _) =>
        {
            authorizations.Add(request.Headers.Authorization?.ToString());
            return Task.FromResult(ProviderResilienceTests.Response(HttpStatusCode.OK));
        });
        using var sut = new AdoRestTransport(endpoint, TimeProvider.System);

        // Act
        await sut.ReadAsync(s_organization, s_probe, "/probe", "application/json", Workspace(null), TimeSpan.FromSeconds(10), Status,
            cancellationToken);

        // Assert
        await Assert.That(authorizations).IsEquivalentTo(new string?[] { null }, CollectionOrdering.Matching);
    }

    /// <summary>
    /// Refuses, before anything is sent, an organization address that is no Azure DevOps Services address, an API
    /// address outside the organization or with a fragment, a host credential and a credential of another provider.
    /// </summary>
    [Test]
    [Arguments("https://example.test/northwind", "https://example.test/northwind/_apis/probe", "AzureDevOps", ProviderGrant.Workspace,
        "The Azure DevOps organization address is unsupported.")]
    [Arguments("https://dev.azure.com/northwind", "https://dev.azure.com/contoso/_apis/probe", "AzureDevOps", ProviderGrant.Workspace,
        "The Azure DevOps API address lies outside the admitted organization.")]
    [Arguments("https://dev.azure.com/northwind", "https://dev.azure.com/northwind/_apis/probe#part", "AzureDevOps", ProviderGrant.Workspace,
        "The Azure DevOps API address lies outside the admitted organization.")]
    [Arguments("https://dev.azure.com/northwind", "https://dev.azure.com/northwind/_apis/probe", "AzureDevOps", ProviderGrant.Host,
        "The Azure DevOps request requires an admitted credential.")]
    [Arguments("https://dev.azure.com/northwind", "https://dev.azure.com/northwind/_apis/probe", "GitHub", ProviderGrant.Workspace,
        "The Azure DevOps request requires an admitted credential.")]
    public async Task Read_ThatMayNotBeSent_IsRefusedBeforeSending(string organization, string address, string provider, ProviderGrant grant,
        string expected, CancellationToken cancellationToken)
    {
        // Arrange
        using var endpoint = new ProviderResilienceTests.ScriptedEndpoint((_, _, _) =>
            Task.FromResult(ProviderResilienceTests.Response(HttpStatusCode.OK)));
        using var sut = new AdoRestTransport(endpoint, TimeProvider.System);
        var credential = new ProviderCredential(provider, grant, "synthetic-token");

        // Act
        InvalidOperationException? failure = await Assert.That(() => sut.ReadAsync(new Uri(organization), new Uri(address), "/probe",
            "application/json", credential, TimeSpan.FromSeconds(10), Status, cancellationToken)).ThrowsExactly<InvalidOperationException>();

        // Assert
        await Assert.That(failure!.Message).IsEqualTo(expected);
        await Assert.That(endpoint.Attempts).IsEqualTo(0);
    }

    /// <summary>
    /// Refuses, before anything is sent, a credential of the right grant that cannot be sent: a workspace token
    /// with a character no token has, and a host credential without a token, which approves no anonymous read.
    /// </summary>
    [Test]
    [Arguments(ProviderGrant.Workspace, "line\nbreak")]
    [Arguments(ProviderGrant.Host, null)]
    public async Task SendRead_WithACredentialThatCannotBeSent_IsRefusedBeforeSending(ProviderGrant grant, string? token,
        CancellationToken cancellationToken)
    {
        // Arrange
        using var endpoint = new ProviderResilienceTests.ScriptedEndpoint((_, _, _) =>
            Task.FromResult(ProviderResilienceTests.Response(HttpStatusCode.OK)));
        using var sut = new AdoRestTransport(endpoint, TimeProvider.System);
        AdoOrganizationUrl.TryCreate(s_organization, out AdoOrganizationUrl? organization);
        using var operation = new ProviderOperation(TimeProvider.System, TimeSpan.FromSeconds(10), cancellationToken);

        // Act
        InvalidOperationException? failure = await Assert.That(() => sut.SendReadAsync(organization!, s_probe, "/probe", "application/json",
            new ProviderCredential("AzureDevOps", grant, token), grant, operation, Status, cancellationToken)).ThrowsExactly<InvalidOperationException>();

        // Assert
        await Assert.That(failure!.Message).IsEqualTo("The Azure DevOps request requires an admitted credential.");
        await Assert.That(endpoint.Attempts).IsEqualTo(0);
    }

    /// <summary>
    /// Names the missing pipeline or clock when a transport is composed without one, for the plain transport and
    /// for the SDK transport that creates its own plain transport.
    /// </summary>
    [Test]
    public async Task Composition_WithoutAPipelineOrAClock_NamesTheMissingArgument()
    {
        // Arrange
        using var endpoint = new ProviderResilienceTests.ScriptedEndpoint((_, _, _) =>
            Task.FromResult(ProviderResilienceTests.Response(HttpStatusCode.OK)));

        // Act
        ArgumentNullException? pipeline = await Assert.That(() => new AdoRestTransport(null!, TimeProvider.System)).ThrowsExactly<ArgumentNullException>();
        ArgumentNullException? clock = await Assert.That(() => new AdoRestTransport(endpoint, null!)).ThrowsExactly<ArgumentNullException>();
        ArgumentNullException? sdkPipeline = await Assert.That(() => new AdoTransport(null!, TimeProvider.System)).ThrowsExactly<ArgumentNullException>();
        ArgumentNullException? sdkClock = await Assert.That(() => new AdoTransport(endpoint, null!)).ThrowsExactly<ArgumentNullException>();

        // Assert
        await Assert.That((pipeline!.ParamName, clock!.ParamName)).IsEqualTo(("pipeline", "clock"));
        await Assert.That((sdkPipeline!.ParamName, sdkClock!.ParamName)).IsEqualTo(("pipeline", "clock"));
    }

    /// <summary>
    /// Names a missing argument of a read before the request leaves with its token.
    /// </summary>
    [Test]
    [Arguments("routeTemplate")]
    [Arguments("mediaType")]
    [Arguments("credential")]
    [Arguments("read")]
    public async Task Read_WithoutAnArgument_NamesItAndSendsNothing(string missing, CancellationToken cancellationToken)
    {
        // Arrange
        using var endpoint = new ProviderResilienceTests.ScriptedEndpoint((_, _, _) =>
            Task.FromResult(ProviderResilienceTests.Response(HttpStatusCode.OK)));
        using var sut = new AdoRestTransport(endpoint, TimeProvider.System);

        // Act
        ArgumentNullException? failure = await Assert.That(() => sut.ReadAsync<HttpStatusCode>(s_organization, s_probe,
            missing == "routeTemplate" ? null! : "/probe", missing == "mediaType" ? null! : "application/json",
            missing == "credential" ? null! : Workspace("synthetic-token"), TimeSpan.FromSeconds(10),
            missing == "read" ? null! : Status, cancellationToken)).ThrowsExactly<ArgumentNullException>();

        // Assert
        await Assert.That(failure!.ParamName).IsEqualTo(missing);
        await Assert.That(endpoint.Attempts).IsEqualTo(0);
    }

    /// <summary>
    /// Reports a read under the source name that the connector publishes, with the method, the route template and
    /// the status code, and without the address.
    /// </summary>
    [Test]
    public async Task Read_ReportsTheRequestUnderTheSourceNameOfTheConnector(CancellationToken cancellationToken)
    {
        // Arrange
        var reported = new ConcurrentQueue<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == "Epic.Connectors.Ado",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStopped = reported.Enqueue
        };
        ActivitySource.AddActivityListener(listener);
        using Activity trace = new Activity("test").Start();
        using var endpoint = new ProviderResilienceTests.ScriptedEndpoint((_, _, _) =>
            Task.FromResult(ProviderResilienceTests.Response(HttpStatusCode.NotFound)));
        using var sut = new AdoRestTransport(endpoint, TimeProvider.System);

        // Act
        await sut.ReadAsync(s_organization, s_probe, "/probe/{id}", "application/json", Workspace("synthetic-token"), TimeSpan.FromSeconds(10),
            Status, cancellationToken);

        // Assert
        Activity? request = await Assert.That(reported.Where(activity => activity.TraceId == trace.TraceId)).HasSingleItem();
        await Assert.That(request!.Source.Name).IsEqualTo("Epic.Connectors.Ado");
        await Assert.That(request.DisplayName).IsEqualTo("GET /probe/{id}");
        await Assert.That(request.Kind).IsEqualTo(ActivityKind.Client);
        await Assert.That(request.TagObjects.OrderBy(tag => tag.Key, StringComparer.Ordinal)).IsEquivalentTo(new KeyValuePair<string, object?>[]
        {
            new("http.request.method", "GET"),
            new("http.response.status_code", 404),
            new("http.route", "/probe/{id}")
        }, CollectionOrdering.Matching);
    }

    /// <summary>
    /// Reports the requests of the SDK under the same source name, with the route that stands for every request of
    /// the SDK.
    /// </summary>
    [Test]
    public async Task SdkRequest_IsReportedUnderTheSameSourceWithTheRouteOfTheSdk()
    {
        // Arrange
        var reported = new ConcurrentQueue<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == "Epic.Connectors.Ado",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStopped = reported.Enqueue
        };
        ActivitySource.AddActivityListener(listener);
        using Activity trace = new Activity("test").Start();
        var api = new AdoWriteDispatchTests.ThreadApi();
        using ProviderResilienceTests.ScriptedEndpoint endpoint = api.Endpoint();
        using var sut = new AdoTransport(endpoint, TimeProvider.System);

        // Act
        await AdoWriteDispatchTests.PostThreadAsync(sut);

        // Assert
        string[] requests = [.. reported.Where(activity => activity.TraceId == trace.TraceId && activity.GetTagItem("http.route") is not null)
            .Select(activity => $"{activity.DisplayName} [{activity.GetTagItem("http.route")}]").Distinct().Order(StringComparer.Ordinal)];
        await Assert.That(requests).IsEquivalentTo(
            ["OPTIONS azure-devops/sdk [azure-devops/sdk]", "POST azure-devops/sdk [azure-devops/sdk]"], CollectionOrdering.Matching);
    }

    /// <summary>
    /// Measures a wait that Azure DevOps states as a date on the clock of the transport, from the plain transport
    /// and from the SDK transport that is built on it.
    /// </summary>
    [Test]
    public async Task ReadRetryAfter_ForADate_MeasuresTheWaitOnTheClockOfTheTransport()
    {
        // Arrange
        var clock = new FakeTimeProvider(new DateTimeOffset(2030, 1, 2, 3, 4, 5, TimeSpan.Zero));
        using var endpoint = new ProviderResilienceTests.ScriptedEndpoint((_, _, _) =>
            Task.FromResult(ProviderResilienceTests.Response(HttpStatusCode.OK)));
        using var sut = new AdoRestTransport(endpoint, clock);
        using var sdkTransport = new AdoTransport(sut);
        using var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
        response.Headers.RetryAfter = new RetryConditionHeaderValue(new DateTimeOffset(2030, 1, 2, 3, 4, 35, TimeSpan.Zero));

        // Act
        TimeSpan? wait = sut.ReadRetryAfter(response);
        TimeSpan? throughSdkTransport = sdkTransport.ReadRetryAfter(response);

        // Assert
        await Assert.That(wait).IsEqualTo(TimeSpan.FromSeconds(30));
        await Assert.That(throughSdkTransport).IsEqualTo(TimeSpan.FromSeconds(30));
    }

    /// <summary>
    /// Publishes one source name for the plain transport, the connector and its diagnostics, so a host that listens
    /// to the published name hears a host that composes the plain transport alone.
    /// </summary>
    [Test]
    public async Task ActivitySourceName_IsTheNameTheConnectorPublishes()
    {
        // Arrange

        // Act
        string rest = AdoRestTransport.ActivitySourceName;
        string connector = AdoConnector.ActivitySourceName;

        // Assert
        await Assert.That(rest).IsEqualTo("Epic.Connectors.Ado");
        await Assert.That(connector).IsEqualTo("Epic.Connectors.Ado");
    }

    /// <summary>
    /// Builds a primary handler that cannot forward a credential to another address and that renews its
    /// connections, from the plain transport and from the SDK transport alike.
    /// </summary>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task CreatePrimaryHandler_FollowsNoRedirectKeepsNoCookiesAndRenewsConnections(bool throughSdkTransport)
    {
        // Arrange

        // Act
        using SocketsHttpHandler handler = throughSdkTransport ? AdoTransport.CreatePrimaryHandler() : AdoRestTransport.CreatePrimaryHandler();

        // Assert
        await Assert.That(handler.AllowAutoRedirect).IsFalse();
        await Assert.That(handler.UseCookies).IsFalse();
        await Assert.That(handler.AutomaticDecompression).IsEqualTo(DecompressionMethods.All);
        await Assert.That(handler.ConnectTimeout).IsEqualTo(TimeSpan.FromSeconds(15));
        await Assert.That(handler.PooledConnectionLifetime).IsEqualTo(TimeSpan.FromMinutes(2));
    }

    /// <summary>
    /// Leaves the pipeline to its owner: disposing the transport stops the transport and not the handler it sends
    /// through.
    /// </summary>
    [Test]
    public async Task Dispose_StopsTheTransportAndLeavesThePipelineToItsOwner(CancellationToken cancellationToken)
    {
        // Arrange
        using var endpoint = new ProviderResilienceTests.ScriptedEndpoint((_, _, _) =>
            Task.FromResult(ProviderResilienceTests.Response(HttpStatusCode.OK)));
        var sut = new AdoRestTransport(endpoint, TimeProvider.System);

        // Act
        sut.Dispose();

        // Assert
        await Assert.That(() => sut.ReadAsync(s_organization, s_probe, "/probe", "application/json", Workspace("synthetic-token"),
            TimeSpan.FromSeconds(10), Status, cancellationToken)).ThrowsExactly<ObjectDisposedException>();
        await Assert.That(endpoint.Disposals).IsEqualTo(0);
    }

    /// <summary>
    /// Builds the SDK transport on a plain transport that someone else owns: both send through the one pipeline,
    /// and disposing the SDK transport leaves the plain transport in use.
    /// </summary>
    [Test]
    public async Task SdkTransport_BuiltOnAPlainTransport_SharesItsPipelineAndDoesNotDisposeIt(CancellationToken cancellationToken)
    {
        // Arrange
        using var endpoint = new ProviderResilienceTests.ScriptedEndpoint((_, _, _) =>
            Task.FromResult(ProviderResilienceTests.Response(HttpStatusCode.OK)));
        using var rest = new AdoRestTransport(endpoint, TimeProvider.System);
        var sut = new AdoTransport(rest);

        // Act
        HttpStatusCode throughSdkTransport = await sut.ReadAsync(s_organization, s_probe, "/probe", "application/json",
            Workspace("synthetic-token"), TimeSpan.FromSeconds(10), Status, cancellationToken);
        sut.Dispose();
        HttpStatusCode afterDisposal = await rest.ReadAsync(s_organization, s_probe, "/probe", "application/json",
            Workspace("synthetic-token"), TimeSpan.FromSeconds(10), Status, cancellationToken);

        // Assert
        await Assert.That(throughSdkTransport).IsEqualTo(HttpStatusCode.OK);
        await Assert.That(afterDisposal).IsEqualTo(HttpStatusCode.OK);
        await Assert.That(endpoint.Attempts).IsEqualTo(2);
        await Assert.That(endpoint.Disposals).IsEqualTo(0);
    }

    /// <summary>
    /// Refuses every send of a disposed SDK transport while the plain transport it borrowed stays in use: a
    /// workspace read, a read within an operation of the connector and a request of the SDK.
    /// </summary>
    [Test]
    public async Task SdkTransport_BuiltOnAPlainTransport_SendsNothingAfterItsDisposal(CancellationToken cancellationToken)
    {
        // Arrange
        using var endpoint = new ProviderResilienceTests.ScriptedEndpoint((_, _, _) =>
            Task.FromResult(ProviderResilienceTests.Response(HttpStatusCode.OK)));
        using var rest = new AdoRestTransport(endpoint, TimeProvider.System);
        var sut = new AdoTransport(rest);
        AdoOrganizationUrl.TryCreate(s_organization, out AdoOrganizationUrl? organization);
        using var sdk = new HttpMessageInvoker(sut.CreateSdkHandler(organization!));
        using var request = new HttpRequestMessage(HttpMethod.Get, s_probe);

        // Act
        sut.Dispose();

        // Assert
        await Assert.That(() => sut.ReadAsync(s_organization, s_probe, "/probe", "application/json", Workspace("synthetic-token"),
            TimeSpan.FromSeconds(10), Status, cancellationToken)).ThrowsExactly<ObjectDisposedException>();
        await Assert.That(() => sut.RunAsync(scope => sut.SendReadAsync(organization!, s_probe, "/probe", "application/json",
            Workspace("synthetic-token"), ProviderGrant.Workspace, scope.Deadline, Status, cancellationToken), cancellationToken))
            .ThrowsExactly<ObjectDisposedException>();
        await Assert.That(() => sut.RunAsync(scope => sdk.SendAsync(request, scope.Deadline.Token), cancellationToken))
            .ThrowsExactly<ObjectDisposedException>();
        await Assert.That(endpoint.Attempts).IsEqualTo(0);
    }

    /// <summary>
    /// Keeps the SDK transport that is built on a pipeline as it was: it owns its plain transport, so disposing it
    /// stops its reads, and it leaves the pipeline to its owner.
    /// </summary>
    [Test]
    public async Task SdkTransport_BuiltOnAPipeline_StopsItsReadsWhenDisposed(CancellationToken cancellationToken)
    {
        // Arrange
        using var endpoint = new ProviderResilienceTests.ScriptedEndpoint((_, _, _) =>
            Task.FromResult(ProviderResilienceTests.Response(HttpStatusCode.OK)));
        var sut = new AdoTransport(endpoint, TimeProvider.System);

        // Act
        sut.Dispose();

        // Assert
        await Assert.That(() => sut.ReadAsync(s_organization, s_probe, "/probe", "application/json", Workspace("synthetic-token"),
            TimeSpan.FromSeconds(10), Status, cancellationToken)).ThrowsExactly<ObjectDisposedException>();
        await Assert.That(endpoint.Disposals).IsEqualTo(0);
    }

    /// <summary>
    /// Names the missing plain transport when the SDK transport is built without one.
    /// </summary>
    [Test]
    public async Task SdkTransport_WithoutAPlainTransport_IsRefused()
    {
        // Arrange

        // Act
        ArgumentNullException? failure = await Assert.That(() => new AdoTransport(null!)).ThrowsExactly<ArgumentNullException>();

        // Assert
        await Assert.That(failure!.ParamName).IsEqualTo("rest");
    }

    /// <summary>
    /// Shows that the SDK transport of Workspace sends through the one plain transport that Workspace registers,
    /// and through no second one: stopping the plain transport stops the reads of the SDK transport.
    /// </summary>
    [Test]
    public async Task WorkspaceComposition_BuildsTheSdkTransportOnItsOnePlainTransport(CancellationToken cancellationToken)
    {
        // Arrange
        using var endpoint = new ProviderResilienceTests.ScriptedEndpoint((_, _, _) =>
            Task.FromResult(ProviderResilienceTests.Response(HttpStatusCode.OK)));
        using ServiceProvider services = ProviderResilienceTests.Sut(false, TimeProvider.System, endpoint);
        AdoRestTransport rest = services.GetRequiredService<AdoRestTransport>();
        AdoTransport sut = services.GetRequiredService<AdoTransport>();

        // Act
        HttpStatusCode whileInUse = await sut.ReadAsync(s_organization, s_probe, "/probe", "application/json", Workspace("synthetic-token"),
            TimeSpan.FromSeconds(10), Status, cancellationToken);
        rest.Dispose();

        // Assert
        await Assert.That(whileInUse).IsEqualTo(HttpStatusCode.OK);
        await Assert.That(() => sut.ReadAsync(s_organization, s_probe, "/probe", "application/json", Workspace("synthetic-token"),
            TimeSpan.FromSeconds(10), Status, cancellationToken)).ThrowsExactly<ObjectDisposedException>();
        await Assert.That(endpoint.Attempts).IsEqualTo(1);
    }

    private static ProviderCredential Workspace(string? token) => new("AzureDevOps", ProviderGrant.Workspace, token);

    private static Task<HttpStatusCode> Status(HttpResponseMessage response, CancellationToken token) => Task.FromResult(response.StatusCode);
}
