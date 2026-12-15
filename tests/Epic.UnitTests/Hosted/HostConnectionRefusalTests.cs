using System.Net;
using System.Text;
using Epic.Infra.Hosted.Http;
using Epic.Infra.Hosted.SignIn;
using Epic.Infra.Hosted.SignIn.Cache;
using Epic.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Epic.UnitTests.Hosted;

/// <summary>
/// Checks what the connection does after the host refused the token of a request with status 401: as whom the request
/// is sent again, with which token, how often, and that the status counts whatever its body is. A token that is renewed
/// before the host can refuse it follows the same rule: the request is sent as the sign-in that it was started with.
/// </summary>
public sealed class HostConnectionRefusalTests
{
    private const string Token = "access-token-one";
    private const string Renewed = "access-token-two";
    private const string Path = "/api/index/catalog";
    private const string Json = "application/json";
    private static readonly byte[] s_body = Encoding.UTF8.GetBytes("""{"name":"Sources"}""");
    private static readonly DateTimeOffset s_now = new(2026, 12, 12, 9, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// A request is sent as one sign-in. While it is at the host, the person signs in again on this PC, as the same
    /// account or as another one, and the host refuses the token of the request. The request is not sent again as the
    /// new sign-in, and the refresh token of the new sign-in is not spent for it.
    /// </summary>
    /// <param name="method">The method of the request.</param>
    /// <param name="cancellationToken">Cancels the request when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C11")]
    [Arguments("GET")]
    [Arguments("PUT")]
    public async Task Send_PersonSignedInAgainBeforeTheHostRefusedTheToken_IsNotSentAgainAsTheNewSignIn(string method,
        CancellationToken cancellationToken)
    {
        // Arrange
        using var store = new MemoryHostTokenStore { Tokens = TestAuthorizationServer.Issued(s_now.AddHours(1)) };
        HostTokens newSignIn = TestAuthorizationServer.Issued(s_now.AddHours(1)) with
        {
            AccessToken = "access-token-of-the-new-sign-in",
            RefreshToken = "refresh-token-of-the-new-sign-in",
            SignIn = "sign-in-two"
        };
        ScriptedHost host = new ScriptedHost()
            .Answer((_, _) =>
            {
                store.Tokens = newSignIn;
                return Task.FromResult(ScriptedHost.Response(401, null, Json));
            })
            .Answer(200, "{}");
        var authorizationServer = new TestAuthorizationServer();
        await using ServiceProvider services = Services(host, authorizationServer, store);
        HostConnection connection = services.GetRequiredService<HostConnection>();

        // Act
        Func<Task> act = () => SendAsync(connection, method, cancellationToken);

        // Assert
        HostUnavailableException failure = (await Assert.That(act).ThrowsExactly<HostUnavailableException>())!;
        await Assert.That((failure.Reason, failure.RequestMayHaveArrived)).IsEqualTo((HostUnavailableReason.SignInChanged, false));
        await Assert.That(host.Requests.Select(request => (request.Method, request.Token ?? "")))
            .IsEquivalentTo([(method, TestAuthorizationServer.AccessToken)]);
        await Assert.That((authorizationServer.Requests.Count, store.Tokens)).IsEqualTo((0, newSignIn));
    }

    /// <summary>
    /// The token of a request is about to expire, so it is renewed before the request is sent. While that renewal waits
    /// for the lock of the kept sign-in, the person signs in again on this PC, as the same account or as another one. The
    /// request was started as the earlier sign-in, so it is not sent as the new one: the host receives nothing.
    /// </summary>
    /// <param name="method">The method of the request.</param>
    /// <param name="cancellationToken">Cancels the request when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C11")]
    [Arguments("GET")]
    [Arguments("PUT")]
    public async Task Send_PersonSignedInAgainWhileTheTokenWasRenewedBeforeSending_IsNotSentAsTheNewSignIn(string method,
        CancellationToken cancellationToken)
    {
        // Arrange
        using var store = new MemoryHostTokenStore { Tokens = TestAuthorizationServer.Issued(s_now.AddSeconds(30)) };
        HostTokens newSignIn = TestAuthorizationServer.Issued(s_now.AddHours(1)) with
        {
            AccessToken = "access-token-of-the-new-sign-in",
            RefreshToken = "refresh-token-of-the-new-sign-in",
            SignIn = "sign-in-two"
        };
        store.WhileWaiting = () => store.Tokens = newSignIn;
        ScriptedHost host = new ScriptedHost().Answer(200, "{}");
        var authorizationServer = new TestAuthorizationServer();
        await using ServiceProvider services = Services(host, authorizationServer, store);
        HostConnection connection = services.GetRequiredService<HostConnection>();

        // Act
        Func<Task> act = () => SendAsync(connection, method, cancellationToken);

        // Assert
        HostUnavailableException failure = (await Assert.That(act).ThrowsExactly<HostUnavailableException>())!;
        await Assert.That((failure.Reason, failure.RequestMayHaveArrived)).IsEqualTo((HostUnavailableReason.SignInChanged, false));
        await Assert.That(failure.Message).Contains("was not sent as the new sign-in").And.DoesNotContain("refused");
        await Assert.That((host.Requests.Count, authorizationServer.Requests.Count, store.Tokens)).IsEqualTo((0, 0, newSignIn));
    }

    /// <summary>
    /// Another local Epic of the person renewed the sign-in while the request was at the host. That is the same
    /// sign-in with a new token, so the request is sent again with it, and no refresh token is spent a second time.
    /// </summary>
    /// <param name="method">The method of the request.</param>
    /// <param name="cancellationToken">Cancels the request when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C11")]
    [Arguments("GET")]
    [Arguments("PUT")]
    public async Task Send_AnotherLocalEpicRenewedTheSignInBeforeTheHostRefusedTheToken_IsSentAgainWithThatToken(string method,
        CancellationToken cancellationToken)
    {
        // Arrange
        using var store = new MemoryHostTokenStore { Tokens = TestAuthorizationServer.Issued(s_now.AddHours(1)) };
        ScriptedHost host = new ScriptedHost()
            .Answer((_, _) =>
            {
                store.Tokens = store.Tokens! with { AccessToken = "access-token-of-the-other-process", RefreshToken = "refresh-token-of-the-other-process" };
                return Task.FromResult(ScriptedHost.Response(401, null, Json));
            })
            .Answer(200, "{}");
        var authorizationServer = new TestAuthorizationServer();
        await using ServiceProvider services = Services(host, authorizationServer, store);
        HostConnection connection = services.GetRequiredService<HostConnection>();

        // Act
        HostAnswer answer = await SendAsync(connection, method, cancellationToken);

        // Assert
        await Assert.That((answer.Status, authorizationServer.Requests.Count)).IsEqualTo((200, 0));
        await Assert.That(host.Requests.Select(request => request.Token ?? ""))
            .IsEquivalentTo([TestAuthorizationServer.AccessToken, "access-token-of-the-other-process"]);
    }

    /// <summary>
    /// The host refuses a token, and the authorization server answers the renewal with that same token. The renewed
    /// sign-in is kept, because the server may have replaced the refresh token with it, and the request is not sent
    /// again with the token that the host refused.
    /// </summary>
    /// <param name="method">The method of the request.</param>
    /// <param name="cancellationToken">Cancels the request when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C11")]
    [Arguments("GET")]
    [Arguments("PUT")]
    public async Task Send_RenewalGivesTheRefusedTokenAgain_KeepsTheRenewedSignInAndAsksForSignInAfterOneRequest(string method,
        CancellationToken cancellationToken)
    {
        // Arrange
        using var store = new MemoryHostTokenStore { Tokens = TestAuthorizationServer.Issued(s_now.AddHours(1)) };
        ScriptedHost host = new ScriptedHost().Answer(401).Answer(200, "{}");
        var authorizationServer = new TestAuthorizationServer
        {
            TokenAnswer = () => TestAuthorizationServer.Json(200,
                TestAuthorizationServer.Grant(TestAuthorizationServer.AccessToken, TestAuthorizationServer.RenewedRefreshToken))
        };
        await using ServiceProvider services = Services(host, authorizationServer, store);
        HostConnection connection = services.GetRequiredService<HostConnection>();

        // Act
        Func<Task> act = () => SendAsync(connection, method, cancellationToken);

        // Assert
        await Assert.That(act).ThrowsExactly<HostSignInRequiredException>();
        await Assert.That(host.Requests.Select(request => request.Token ?? "")).IsEquivalentTo([TestAuthorizationServer.AccessToken]);
        await Assert.That((store.Tokens?.AccessToken, store.Tokens?.RefreshToken))
            .IsEqualTo((TestAuthorizationServer.AccessToken, TestAuthorizationServer.RenewedRefreshToken));
    }

    /// <summary>
    /// One read is sent once more after a transient failure and once more after a renewed token (DEC-C07). The renewal
    /// gives it no second repeat for a transient failure.
    /// </summary>
    /// <param name="failure">How the host fails for a moment.</param>
    /// <param name="cancellationToken">Cancels the read when the test run stops.</param>
    [Test]
    [EpicRequirement("DEC-C07")]
    [Arguments("status 503")]
    [Arguments("connection lost")]
    public async Task ReadAsync_TransientFailureBeforeAndAfterARenewal_IsSentThreeTimesAndNoMore(string failure, CancellationToken cancellationToken)
    {
        // Arrange
        var host = new ScriptedHost();
        Transient(host, failure).Answer(401);
        Transient(host, failure).Answer(200, "{}");
        using HostTransport transport = Transport(host);
        HostConnection connection = Sut(transport, new FixedHostTokens(Token, Renewed));

        // Act
        int? status = null;
        HostUnavailableReason? reason = null;
        try
        {
            status = (await connection.ReadAsync(Path, Json, 1024, cancellationToken)).Status;
        }
        catch (HostUnavailableException unavailable)
        {
            reason = unavailable.Reason;
        }

        // Assert
        await Assert.That(host.Requests.Select(request => request.Token ?? "")).IsEquivalentTo([Token, Token, Renewed]);
        await Assert.That((status, reason)).IsEqualTo(failure == "status 503" ? (503, null) : (null, HostUnavailableReason.NoAnswer));
    }

    /// <summary>
    /// A read that was not repeated before the renewal still has its one repeat after it.
    /// </summary>
    /// <param name="cancellationToken">Cancels the read when the test run stops.</param>
    [Test]
    [EpicRequirement("DEC-C07")]
    public async Task ReadAsync_TransientStatusOnlyAfterARenewal_IsSentOnceMore(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost().Answer(401).Answer(503).Answer(200, "{}");
        using HostTransport transport = Transport(host);
        HostConnection connection = Sut(transport, new FixedHostTokens(Token, Renewed, keepRenewal: true));

        // Act
        HostAnswer answer = await connection.ReadAsync(Path, Json, 1024, cancellationToken);

        // Assert
        await Assert.That(answer.Status).IsEqualTo(200);
        await Assert.That(host.Requests.Select(request => request.Token ?? "")).IsEquivalentTo([Token, Renewed, Renewed]);
    }

    /// <summary>
    /// Status 401 says that nothing was carried out, whatever comes with it. A body that is too large or that breaks
    /// off does not turn the refusal into an answer that is missing, so the token is renewed and the write sent again.
    /// </summary>
    /// <param name="body">What is wrong with the body of the refusal.</param>
    /// <param name="cancellationToken">Cancels the write when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C11")]
    [Arguments("above the limit, with its length stated")]
    [Arguments("above the limit, without a stated length")]
    [Arguments("broken off")]
    public async Task WriteAsync_RefusalWhoseBodyCannotBeRead_IsStillARefusalAndIsSentAgainWithTheRenewedToken(string body,
        CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost()
            .Answer((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized)
            {
                Content = body switch
                {
                    "above the limit, with its length stated" => new ByteArrayContent(new byte[101]),
                    "above the limit, without a stated length" => new StreamContent(new UnseekableStream(new byte[101])),
                    _ => new StreamContent(new BrokenStream())
                }
            }))
            .Answer(200, "{}");
        using HostTransport transport = Transport(host);
        HostConnection connection = Sut(transport, new FixedHostTokens(Token, Renewed));

        // Act
        int? status = null;
        HostUnavailableReason? reason = null;
        try
        {
            status = (await connection.WriteAsync(HttpMethod.Put, Path, s_body, 100, cancellationToken)).Status;
        }
        catch (HostUnavailableException unavailable)
        {
            reason = unavailable.Reason;
        }

        // Assert
        await Assert.That((status, reason)).IsEqualTo((200, null));
        await Assert.That(host.Requests.Select(request => (request.Method, request.Token ?? ""))).IsEquivalentTo([("PUT", Token), ("PUT", Renewed)]);
    }

    /// <summary>
    /// A definitive refusal protects callers from treating an unsent change as a possibly committed write.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-C15")]
    [Arguments(413, true)]
    [Arguments(413, false)]
    [Arguments(429, true)]
    [Arguments(429, false)]
    public async Task WriteAsync_RefusalWithUnreadableDetails_PreservesStatusAndHeaders(int status, bool oversized,
        CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost().Answer((_, _) => Task.FromResult(new HttpResponseMessage((HttpStatusCode)status)
        {
            Headers = { RetryAfter = new(TimeSpan.FromSeconds(7)) },
            Content = oversized ? new ByteArrayContent(new byte[101]) : new StreamContent(new BrokenStream())
        }));
        using HostTransport transport = Transport(host);
        HostConnection connection = Sut(transport, new FixedHostTokens(Token, Renewed));

        // Act
        HostAnswer answer = await connection.WriteAsync(HttpMethod.Put, Path, s_body, 100, cancellationToken);

        // Assert
        await Assert.That((answer.Status, answer.RetryAfter, answer.Body.Length, host.Requests.Count))
            .IsEqualTo((status, (TimeSpan?)TimeSpan.FromSeconds(7), 0, 1));
    }

    private static ScriptedHost Transient(ScriptedHost host, string failure) => failure == "status 503"
        ? host.Answer(503)
        : host.Fail(new IOException("The connection was closed."));

    private static Task<HostAnswer> SendAsync(HostConnection connection, string method, CancellationToken cancellationToken) => method == "GET"
        ? connection.ReadAsync(Path, Json, 1024, cancellationToken)
        : connection.WriteAsync(new HttpMethod(method), Path, s_body, 1024, cancellationToken);

    private static HostTransport Transport(ScriptedHost host) => new(host, TimeSpan.FromSeconds(30));

    private static HostConnection Sut(HostTransport transport, IHostAccessTokens tokens) => new(ConnectedIndex.Settings, transport, tokens);

    // The connection as local Epic runs it, with the token source that reads the kept sign-in: the host and the
    // authorization server are the only things that the network holds.
    private static ServiceProvider Services(ScriptedHost host, TestAuthorizationServer authorizationServer, MemoryHostTokenStore store)
    {
        var services = new ServiceCollection();
        services.AddSingleton(_ => new HostTransport(new Network(host, authorizationServer), TimeSpan.FromSeconds(30)));
        services.AddSingleton<IHostTokenStore>(store);
        services.AddSingleton<TimeProvider>(new StoppedClock(s_now));
        services.AddHostConnection(ConnectedIndex.Settings);
        return services.BuildServiceProvider();
    }

    /// <summary>
    /// Sends a request to the host or to the authorization server, by the name in its address.
    /// </summary>
    private sealed class Network(ScriptedHost host, TestAuthorizationServer authorizationServer) : HttpMessageHandler
    {
        private readonly HttpMessageInvoker _host = new(host, disposeHandler: true);
        private readonly HttpMessageInvoker _authorizationServer = new(authorizationServer, disposeHandler: true);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            (request.RequestUri!.Host == "epic.test" ? _host : _authorizationServer).SendAsync(request, cancellationToken);

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _host.Dispose();
                _authorizationServer.Dispose();
            }

            base.Dispose(disposing);
        }
    }

    private sealed class UnseekableStream(byte[] bytes) : MemoryStream(bytes)
    {
        public override bool CanSeek => false;
    }

    /// <summary>
    /// A body whose connection closes before its first byte arrives.
    /// </summary>
    private sealed class BrokenStream() : MemoryStream(new byte[1])
    {
        public override bool CanSeek => false;

        public override int Read(byte[] buffer, int offset, int count) => throw Lost();

        public override int Read(Span<byte> buffer) => throw Lost();

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            Task.FromException<int>(Lost());

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            ValueTask.FromException<int>(Lost());

        private static IOException Lost() => new("The connection was closed.");
    }
}
