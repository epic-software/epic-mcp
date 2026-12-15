using System.Diagnostics;
using System.Net;
using System.Text;
using Epic.Infra.Hosted.Addressing;
using Epic.Infra.Hosted.Http;
using Epic.Infra.Hosted.SignIn;
using Epic.Testing;

namespace Epic.UnitTests.Hosted;

/// <summary>
/// Checks the rules of the connection to a host against a scripted host: where the token goes, when a request is
/// repeated, and which answers are refused.
/// </summary>
public sealed class HostConnectionTests
{
    private const string Token = "access-token-one";
    private const string Renewed = "access-token-two";
    private const string Path = "/api/index/catalog";
    private const string Json = "application/json";
    private static readonly byte[] s_body = Encoding.UTF8.GetBytes("""{"name":"Sources"}""");

    [Test]
    [EpicRequirement("REQ-C08")]
    public async Task ReadAsync_SignedIn_SendsOneGetWithTheBearerTokenToTheHost(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost().Answer(200, """{"ok":true}""");
        using HostTransport transport = Transport(host);
        HostConnection connection = Connection(transport, new FixedHostTokens(Token));

        // Act
        HostAnswer answer = await connection.ReadAsync(Path, Json, 1024, cancellationToken);

        // Assert
        await Assert.That((answer.Status, answer.MediaType, Encoding.UTF8.GetString(answer.Body.Span))).IsEqualTo((200, Json, """{"ok":true}"""));
        await Assert.That(host.Requests).IsEquivalentTo(
            [new ReceivedRequest("GET", new Uri("https://epic.test/api/index/catalog"), "Bearer", Token, null, null, Json)]);
    }

    [Test]
    [EpicRequirement("REQ-C08")]
    public async Task ReadAsync_WithQueryValues_SendsThemEscapedInTheAddress(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost().Answer(200, """{"ok":true}""");
        using HostTransport transport = Transport(host);
        HostConnection connection = Connection(transport, new FixedHostTokens(Token));

        // Act
        await connection.ReadAsync(Path, [new("maxBytes", "512"), new("after", "i.one two")], Json, 1024, cancellationToken);

        // Assert
        await Assert.That(host.Requests).IsEquivalentTo([new ReceivedRequest("GET",
            new Uri("https://epic.test/api/index/catalog?maxBytes=512&after=i.one%20two"), "Bearer", Token, null, null, Json)]);
    }

    [Test]
    [EpicRequirement("REQ-C08")]
    public async Task WriteAsync_SignedIn_SendsTheJsonOnce(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost().Answer(200, "{}");
        using HostTransport transport = Transport(host);
        HostConnection connection = Connection(transport, new FixedHostTokens(Token));

        // Act
        await connection.WriteAsync(HttpMethod.Post, "/api/index/folders", s_body, 1024, cancellationToken);

        // Assert
        await Assert.That(host.Requests).IsEquivalentTo(
            [new ReceivedRequest("POST", new Uri("https://epic.test/api/index/folders"), "Bearer", Token, Json, """{"name":"Sources"}""", Json)]);
    }

    /// <summary>
    /// Every request names local Epic and the version of its build in the user agent. Beside it a request carries the
    /// token and the media type it accepts, and no other header, so nothing names the person or the PC.
    /// </summary>
    /// <param name="method">The method of the request.</param>
    /// <param name="cancellationToken">Cancels the request when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C14")]
    [Arguments("GET")]
    [Arguments("POST")]
    public async Task Send_SignedIn_NamesLocalEpicAndItsBuildAndNothingElseAboutTheSender(string method, CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost().Answer(200, "{}");
        using HostTransport transport = Transport(host);
        HostConnection connection = Connection(transport, new FixedHostTokens(Token));

        // Act
        await SendAsync(connection, method, cancellationToken);

        // Assert
        IReadOnlyDictionary<string, string> headers = (await Assert.That(host.Headers).HasSingleItem())!;
        await Assert.That(string.Join(',', headers.Keys.Order(StringComparer.Ordinal))).IsEqualTo("Accept,Authorization,User-Agent");
        await Assert.That(headers["User-Agent"]).IsEqualTo(HostUserAgent.Value.ToString());
        await Assert.That(headers["User-Agent"]).Matches(@"^Epic\.Mcp\.Host/[0-9A-Za-z][0-9A-Za-z.+\-]{0,63}$");
    }

    /// <summary>
    /// The version in the user agent is the one the build stamped, with a long commit shortened. Text that is not a
    /// version is not sent.
    /// </summary>
    /// <param name="stamped">The informational version of the build, or null when it has none.</param>
    /// <param name="expected">The version that the host is told.</param>
    [Test]
    [EpicRequirement("REQ-C14")]
    [Arguments("1.4.0", "1.4.0")]
    [Arguments("1.4.0-beta.3", "1.4.0-beta.3")]
    [Arguments("1.4.0+0778cbd33d9aa4dbb062021ba57682a15c4bcb26", "1.4.0+0778cbd33d9a")]
    [Arguments(" 1.4.0 ", "1.4.0")]
    [Arguments("1.4.0 on DESKTOP-ONE", "0.0.0-dev")]
    [Arguments("", "0.0.0-dev")]
    [Arguments(null, "0.0.0-dev")]
    public async Task Create_StampedVersion_SendsAVersionAndNoOtherText(string? stamped, string expected)
    {
        // Act
        string actual = HostUserAgent.Create(stamped).ToString();

        // Assert
        await Assert.That(actual).IsEqualTo($"Epic.Mcp.Host/{expected}");
    }

    [Test]
    [EpicRequirement("REQ-C11")]
    public async Task ReadAsync_NobodySignedIn_AsksForSignInAndSendsNothing(CancellationToken cancellationToken)
    {
        // Arrange
        var host = new ScriptedHost();
        using HostTransport transport = Transport(host);
        HostConnection connection = Connection(transport, new FixedHostTokens(null));

        // Act
        Func<Task> act = () => connection.ReadAsync(Path, Json, 1024, cancellationToken);

        // Assert
        await Assert.That(act).ThrowsExactly<HostSignInRequiredException>();
        await Assert.That(host.Requests).IsEmpty();
    }

    [Test]
    [EpicRequirement("REQ-C11")]
    [Arguments("GET")]
    [Arguments("PUT")]
    public async Task Send_RefusedTokenThatCanBeRenewed_RepeatsOnceWithTheNewToken(string method, CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost().Answer(401).Answer(200, "{}");
        var tokens = new FixedHostTokens(Token, Renewed);
        using HostTransport transport = Transport(host);
        HostConnection connection = Connection(transport, tokens);

        // Act
        HostAnswer answer = await SendAsync(connection, method, cancellationToken);

        // Assert
        await Assert.That(answer.Status).IsEqualTo(200);
        await Assert.That(host.Requests.Select(request => (request.Method, request.Token ?? ""))).IsEquivalentTo([(method, Token), (method, Renewed)]);
        await Assert.That(tokens.Refused).IsEquivalentTo([Token]);
    }

    [Test]
    [EpicRequirement("REQ-C11")]
    public async Task ReadAsync_RefusedTokenThatCannotBeRenewed_AsksForSignInAfterOneRequest(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost().Answer(401);
        using HostTransport transport = Transport(host);
        HostConnection connection = Connection(transport, new FixedHostTokens(Token));

        // Act
        Func<Task> act = () => connection.ReadAsync(Path, Json, 1024, cancellationToken);

        // Assert
        await Assert.That(act).ThrowsExactly<HostSignInRequiredException>();
        await Assert.That(host.Requests.Count).IsEqualTo(1);
    }

    [Test]
    [EpicRequirement("REQ-C11")]
    public async Task ReadAsync_RenewedTokenRefusedToo_AsksForSignInAfterTwoRequests(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost().Answer(401).Answer(401);
        using HostTransport transport = Transport(host);
        HostConnection connection = Connection(transport, new FixedHostTokens(Token, Renewed));

        // Act
        Func<Task> act = () => connection.ReadAsync(Path, Json, 1024, cancellationToken);

        // Assert
        await Assert.That(act).ThrowsExactly<HostSignInRequiredException>();
        await Assert.That(host.Requests.Select(request => request.Token ?? "")).IsEquivalentTo([Token, Renewed]);
    }

    [Test]
    [EpicRequirement("REQ-C08")]
    [Arguments(301)]
    [Arguments(302)]
    [Arguments(307)]
    [Arguments(308)]
    public async Task ReadAsync_Redirect_IsNotFollowedAndTheTokenIsNotSentAgain(int status, CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost().Answer((_, _) =>
        {
            HttpResponseMessage response = ScriptedHost.Response(status, null, Json);
            response.Headers.Location = new("https://other.test/api/index/catalog");
            return Task.FromResult(response);
        });
        using HostTransport transport = Transport(host);
        HostConnection connection = Connection(transport, new FixedHostTokens(Token, Renewed));

        // Act
        Func<Task> act = () => connection.ReadAsync(Path, Json, 1024, cancellationToken);

        // Assert
        HostUnavailableException failure = (await Assert.That(act).ThrowsExactly<HostUnavailableException>())!;
        await Assert.That(failure.Reason).IsEqualTo(HostUnavailableReason.Redirected);
        await Assert.That(host.Requests.Select(request => request.Address.Host)).IsEquivalentTo(["epic.test"]);
    }

    /// <summary>
    /// A redirect answers a write without saying whether the host carried it out: with 303 a host says where the result
    /// of a write is, and after any other redirect local Epic cannot tell. The redirect is not followed, so the write
    /// is reported as one that may have arrived, and it is not sent again.
    /// </summary>
    /// <param name="method">The method of the write.</param>
    /// <param name="status">The status of the redirect.</param>
    /// <param name="cancellationToken">Cancels the write when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C05")]
    [Arguments("POST", 303)]
    [Arguments("PUT", 303)]
    [Arguments("POST", 301)]
    [Arguments("POST", 302)]
    [Arguments("POST", 307)]
    [Arguments("PUT", 308)]
    public async Task WriteAsync_Redirect_IsNotFollowedAndSaysTheWriteMayHaveArrived(string method, int status, CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost().Answer((_, _) =>
        {
            HttpResponseMessage response = ScriptedHost.Response(status, null, Json);
            response.Headers.Location = new("https://other.test/api/index/catalog");
            return Task.FromResult(response);
        });
        using HostTransport transport = Transport(host);
        HostConnection connection = Connection(transport, new FixedHostTokens(Token, Renewed));

        // Act
        Func<Task> act = () => connection.WriteAsync(new HttpMethod(method), Path, s_body, 1024, cancellationToken);

        // Assert
        HostUnavailableException failure = (await Assert.That(act).ThrowsExactly<HostUnavailableException>())!;
        await Assert.That((failure.Reason, failure.RequestMayHaveArrived)).IsEqualTo((HostUnavailableReason.Redirected, true));
        await Assert.That(host.Requests.Select(request => (request.Method, request.Address.Host))).IsEquivalentTo([(method, "epic.test")]);
    }

    [Test]
    [EpicRequirement("REQ-C08")]
    public async Task CreatePrimaryHandler_ForRealUse_FollowsNoRedirectAndKeepsNoCookies()
    {
        // Act
        using SocketsHttpHandler handler = HostTransport.CreatePrimaryHandler();

        // Assert
        await Assert.That((handler.AllowAutoRedirect, handler.UseCookies)).IsEqualTo((false, false));
    }

    [Test]
    [EpicRequirement("DEC-C07")]
    [Arguments(502)]
    [Arguments(503)]
    [Arguments(504)]
    public async Task ReadAsync_TransientStatus_IsSentOnceMore(int status, CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost().Answer(status).Answer(200, "{}");
        using HostTransport transport = Transport(host);
        HostConnection connection = Connection(transport, new FixedHostTokens(Token));

        // Act
        HostAnswer answer = await connection.ReadAsync(Path, Json, 1024, cancellationToken);

        // Assert
        await Assert.That((answer.Status, host.Requests.Count)).IsEqualTo((200, 2));
    }

    [Test]
    [EpicRequirement("DEC-C07")]
    public async Task ReadAsync_TransientStatusTwice_ReturnsTheSecondAnswer(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost().Answer(503).Answer(503);
        using HostTransport transport = Transport(host);
        HostConnection connection = Connection(transport, new FixedHostTokens(Token));

        // Act
        HostAnswer answer = await connection.ReadAsync(Path, Json, 1024, cancellationToken);

        // Assert
        await Assert.That((answer.Status, host.Requests.Count)).IsEqualTo((503, 2));
    }

    [Test]
    [EpicRequirement("DEC-C07")]
    public async Task ReadAsync_ConnectionLostOnce_IsSentOnceMore(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost().Fail(new HttpRequestException("The connection was reset.")).Answer(200, "{}");
        using HostTransport transport = Transport(host);
        HostConnection connection = Connection(transport, new FixedHostTokens(Token));

        // Act
        HostAnswer answer = await connection.ReadAsync(Path, Json, 1024, cancellationToken);

        // Assert
        await Assert.That((answer.Status, host.Requests.Count)).IsEqualTo((200, 2));
    }

    [Test]
    [EpicRequirement("DEC-C07")]
    public async Task WriteAsync_TransientStatus_IsNotRepeated(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost().Answer(503);
        using HostTransport transport = Transport(host);
        HostConnection connection = Connection(transport, new FixedHostTokens(Token));

        // Act
        HostAnswer answer = await connection.WriteAsync(HttpMethod.Post, Path, s_body, 1024, cancellationToken);

        // Assert
        await Assert.That((answer.Status, host.Requests.Count)).IsEqualTo((503, 1));
    }

    [Test]
    [EpicRequirement("REQ-C05")]
    [Arguments(HttpRequestError.NameResolutionError)]
    [Arguments(HttpRequestError.ConnectionError)]
    [Arguments(HttpRequestError.SecureConnectionError)]
    [Arguments(HttpRequestError.ProxyTunnelError)]
    public async Task WriteAsync_NoConnection_SaysTheWriteNeverLeft(HttpRequestError error, CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost().Fail(new HttpRequestException(error, "No connection."));
        using HostTransport transport = Transport(host);
        HostConnection connection = Connection(transport, new FixedHostTokens(Token));

        // Act
        Func<Task> act = () => connection.WriteAsync(HttpMethod.Put, Path, s_body, 1024, cancellationToken);

        // Assert
        HostUnavailableException failure = (await Assert.That(act).ThrowsExactly<HostUnavailableException>())!;
        await Assert.That((failure.Reason, failure.RequestMayHaveArrived)).IsEqualTo((HostUnavailableReason.NoConnection, false));
    }

    /// <summary>
    /// A connection that is not made within the connect timeout carries nothing, so a write did not leave and a read is
    /// sent once more. The real handler is used, because the form in which it reports that timeout is what the transport
    /// has to know.
    /// </summary>
    /// <remarks>
    /// The attempts are counted in front of the handler. The connect timeout also runs while a connection waits for a
    /// thread, so on a busy machine it can end before the connect callback is called.
    /// </remarks>
    /// <param name="writes">True for a write, false for a read.</param>
    /// <param name="attempts">How often the request is handed to the handler.</param>
    /// <param name="cancellationToken">Cancels the request when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C05")]
    [Arguments(true, 1)]
    [Arguments(false, 2)]
    public async Task Request_ConnectionThatIsNotMadeInTime_NeverLeft(bool writes, int attempts, CancellationToken cancellationToken)
    {
        // Arrange
        var handler = new CountingHandler(new SocketsHttpHandler
        {
            UseProxy = false,
            ConnectTimeout = TimeSpan.FromMilliseconds(50),
            ConnectCallback = static async (_, token) =>
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
                throw new UnreachableException();
            }
        });
        using var transport = new HostTransport(handler, TimeSpan.FromSeconds(30));
        HostConnection connection = Connection(transport, new FixedHostTokens(Token));

        // Act
        Func<Task> act = writes
            ? () => connection.WriteAsync(HttpMethod.Put, Path, s_body, 1024, cancellationToken)
            : () => connection.ReadAsync(Path, Json, 1024, cancellationToken);

        // Assert
        HostUnavailableException failure = (await Assert.That(act).ThrowsExactly<HostUnavailableException>())!;
        await Assert.That((failure.Reason, failure.RequestMayHaveArrived, handler.Requests))
            .IsEqualTo((HostUnavailableReason.NoConnection, false, attempts));
    }

    [Test]
    [EpicRequirement("REQ-C05")]
    public async Task WriteAsync_ConnectionLostAfterSending_SaysTheWriteMayHaveArrivedAndIsNotRepeated(CancellationToken cancellationToken)
    {
        // Arrange
        var lost = new IOException("The connection was closed.");
        ScriptedHost host = new ScriptedHost().Fail(lost);
        using HostTransport transport = Transport(host);
        HostConnection connection = Connection(transport, new FixedHostTokens(Token));

        // Act
        Func<Task> act = () => connection.WriteAsync(HttpMethod.Put, Path, s_body, 1024, cancellationToken);

        // Assert
        HostUnavailableException failure = (await Assert.That(act).ThrowsExactly<HostUnavailableException>())!;
        await Assert.That((failure.Reason, failure.RequestMayHaveArrived, failure.InnerException, host.Requests.Count))
            .IsEqualTo((HostUnavailableReason.NoAnswer, true, lost, 1));
    }

    /// <summary>
    /// For an answer that is no valid HTTP, .NET quotes the line that it cannot read. A host, or a proxy in front of it,
    /// can repeat the token of the request there, and a log writes a failure with everything behind it.
    /// </summary>
    /// <param name="where">Where .NET puts the quote.</param>
    /// <param name="cancellationToken">Cancels the write when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C08")]
    [Arguments("in the failure of the request")]
    [Arguments("behind the failure of the request")]
    [Arguments("in the failure of the body")]
    public async Task WriteAsync_AnswerThatIsNoHttpRepeatsTheToken_LeavesItOutOfTheWholeFailure(string where, CancellationToken cancellationToken)
    {
        // Arrange
        const string Quote = "Received an invalid header line: 'Authorization Bearer " + Token + "'.";
        Exception failed = where switch
        {
            "in the failure of the request" => new HttpRequestException(HttpRequestError.InvalidResponse, Quote),
            "behind the failure of the request" => new HttpRequestException(HttpRequestError.InvalidResponse,
                "An error occurred while sending the request.", new HttpIOException(HttpRequestError.InvalidResponse, Quote)),
            _ => new HttpIOException(HttpRequestError.InvalidResponse, Quote)
        };
        ScriptedHost host = new ScriptedHost().Fail(failed);
        using HostTransport transport = Transport(host);
        HostConnection connection = Connection(transport, new FixedHostTokens(Token));

        // Act
        Func<Task> act = () => connection.WriteAsync(HttpMethod.Put, Path, s_body, 1024, cancellationToken);

        // Assert
        HostUnavailableException failure = (await Assert.That(act).ThrowsExactly<HostUnavailableException>())!;
        await Assert.That((failure.Reason, failure.RequestMayHaveArrived)).IsEqualTo((HostUnavailableReason.NoAnswer, true));
        await Assert.That($"{failure}").Contains("not valid HTTP").And.DoesNotContain(Token);
    }

    [Test]
    [EpicRequirement("REQ-C15")]
    [Arguments(true)]
    [Arguments(false)]
    public async Task ReadAsync_AnswerAboveTheLimit_IsRefused(bool statesItsLength, CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost().Answer((_, _) =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = statesItsLength ? new ByteArrayContent(new byte[101]) : new StreamContent(new UnseekableStream(new byte[101]))
            };
            return Task.FromResult(response);
        });
        using HostTransport transport = Transport(host);
        HostConnection connection = Connection(transport, new FixedHostTokens(Token));

        // Act
        Func<Task> act = () => connection.ReadAsync(Path, Json, 100, cancellationToken);

        // Assert
        HostUnavailableException failure = (await Assert.That(act).ThrowsExactly<HostUnavailableException>())!;
        await Assert.That(failure.Reason).IsEqualTo(HostUnavailableReason.AnswerTooLarge);
    }

    [Test]
    [EpicRequirement("REQ-C15")]
    public async Task ReadAsync_AnswerExactlyAtTheLimit_IsAccepted(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost().Answer(200, new byte[100], "application/octet-stream");
        using HostTransport transport = Transport(host);
        HostConnection connection = Connection(transport, new FixedHostTokens(Token));

        // Act
        HostAnswer answer = await connection.ReadAsync(Path, Json, 100, cancellationToken);

        // Assert
        await Assert.That(answer.Body.Length).IsEqualTo(100);
    }

    [Test]
    [EpicRequirement("REQ-C04")]
    public async Task WriteAsync_NoAnswerWithinTheBudget_TimesOutAsPossiblyArrived(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost().NeverAnswer();
        using var transport = new HostTransport(host, TimeSpan.FromMilliseconds(50));
        HostConnection connection = Connection(transport, new FixedHostTokens(Token));

        // Act
        Func<Task> act = () => connection.WriteAsync(HttpMethod.Put, Path, s_body, 1024, cancellationToken);

        // Assert
        HostUnavailableException failure = (await Assert.That(act).ThrowsExactly<HostUnavailableException>())!;
        await Assert.That((failure.Reason, failure.RequestMayHaveArrived)).IsEqualTo((HostUnavailableReason.TimedOut, true));
    }

    [Test]
    [EpicRequirement("REQ-C04")]
    public async Task ReadAsync_CallerCancels_EndsWithTheCallersCancellation(CancellationToken cancellationToken)
    {
        // Arrange
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        ScriptedHost host = new ScriptedHost().Answer(async (_, token) =>
        {
            await caller.CancelAsync();
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            throw new InvalidOperationException("The wait ended without a cancellation.");
        });
        using HostTransport transport = Transport(host);
        HostConnection connection = Connection(transport, new FixedHostTokens(Token));

        // Act
        Func<Task> act = () => connection.ReadAsync(Path, Json, 1024, caller.Token);

        // Assert
        OperationCanceledException cancelled = (await Assert.That(act).ThrowsExactly<OperationCanceledException>())!;
        await Assert.That(cancelled.CancellationToken).IsEqualTo(caller.Token);
    }

    [Test]
    [EpicRequirement("REQ-C08")]
    [Arguments("GET")]
    [Arguments("DELETE")]
    [Arguments("PATCH")]
    public async Task WriteAsync_OtherMethodThanPostOrPut_IsRefusedBeforeAnythingIsSent(string method, CancellationToken cancellationToken)
    {
        // Arrange
        var host = new ScriptedHost();
        using HostTransport transport = Transport(host);
        HostConnection connection = Connection(transport, new FixedHostTokens(Token));

        // Act
        Func<Task> act = () => connection.WriteAsync(new HttpMethod(method), Path, s_body, 1024, cancellationToken);

        // Assert
        await Assert.That(act).ThrowsExactly<ArgumentException>();
        await Assert.That(host.Requests).IsEmpty();
    }

    [Test]
    [EpicRequirement("REQ-C15")]
    [Arguments("7", 7)]
    [Arguments("0", 0)]
    [Arguments("Wed, 21 Oct 2037 07:28:00 GMT", null)]
    [Arguments("soon", null)]
    public async Task ReadAsync_AnswerThatNamesATimeToWait_CarriesItOnlyAsANumberOfSeconds(string retryAfter, int? seconds,
        CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost().Answer(429, new Dictionary<string, string> { ["Retry-After"] = retryAfter });
        using HostTransport transport = Transport(host);
        HostConnection connection = Connection(transport, new FixedHostTokens(Token));

        // Act
        HostAnswer answer = await connection.ReadAsync(Path, Json, 1024, cancellationToken);

        // Assert
        await Assert.That((answer.Status, answer.RetryAfter)).IsEqualTo((429, seconds is { } count ? TimeSpan.FromSeconds(count) : (TimeSpan?)null));
    }

    [Test]
    [EpicRequirement("REQ-C15")]
    [Arguments("\"v1\"", "\"v1\"")]
    [Arguments("W/\"v1\"", null)]
    [Arguments("v1", null)]
    public async Task ReadAsync_AnswerWithAnEntityTag_CarriesOnlyAStrongOne(string tag, string? expected, CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost().Answer(200, new Dictionary<string, string> { ["ETag"] = tag }, "# One", "text/markdown");
        using HostTransport transport = Transport(host);
        HostConnection connection = Connection(transport, new FixedHostTokens(Token));

        // Act
        HostAnswer answer = await connection.ReadAsync(Path, "text/markdown", 1024, cancellationToken);

        // Assert
        await Assert.That(answer.EntityTag).IsEqualTo(expected);
    }

    [Test]
    [EpicRequirement("REQ-C08")]
    public async Task ReadAsync_WithTheTagOfAHeldBody_NamesItAndTakesNotModifiedAsAnAnswer(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost().Answer(304, new Dictionary<string, string> { ["ETag"] = "\"v1\"" });
        using HostTransport transport = Transport(host);
        HostConnection connection = Connection(transport, new FixedHostTokens(Token));

        // Act
        HostAnswer answer = await connection.ReadAsync(Path, "text/markdown", "\"v1\"", 1024, cancellationToken);

        // Assert
        await Assert.That((answer.Status, answer.Body.Length, answer.EntityTag)).IsEqualTo((304, 0, "\"v1\""));
        await Assert.That((host.Headers[0].GetValueOrDefault("If-None-Match"), host.Requests[0].Token)).IsEqualTo(("\"v1\"", Token));
    }

    [Test]
    [EpicRequirement("REQ-C08")]
    public async Task ReadAsync_WithoutAHeldBody_SendsNoTagAndRefusesNotModifiedLikeARedirect(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost().Answer(304);
        using HostTransport transport = Transport(host);
        HostConnection connection = Connection(transport, new FixedHostTokens(Token));

        // Act
        Func<Task> act = () => connection.ReadAsync(Path, "text/markdown", null, 1024, cancellationToken);

        // Assert
        HostUnavailableException failure = (await Assert.That(act).ThrowsExactly<HostUnavailableException>())!;
        await Assert.That((failure.Reason, host.Requests.Count, host.Headers[0].ContainsKey("If-None-Match")))
            .IsEqualTo((HostUnavailableReason.Redirected, 1, false));
    }

    [Test]
    [EpicRequirement("REQ-C08")]
    [Arguments(301)]
    [Arguments(302)]
    [Arguments(307)]
    public async Task ReadAsync_RedirectForARequestThatNamesATag_IsStillNotFollowed(int status, CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost().Answer(status);
        using HostTransport transport = Transport(host);
        HostConnection connection = Connection(transport, new FixedHostTokens(Token));

        // Act
        Func<Task> act = () => connection.ReadAsync(Path, "text/markdown", "\"v1\"", 1024, cancellationToken);

        // Assert
        HostUnavailableException failure = (await Assert.That(act).ThrowsExactly<HostUnavailableException>())!;
        await Assert.That((failure.Reason, host.Requests.Count)).IsEqualTo((HostUnavailableReason.Redirected, 1));
    }

    [Test]
    [EpicRequirement("REQ-C08")]
    [Arguments("W/\"v1\"")]
    [Arguments("v1")]
    [Arguments("")]
    public async Task ReadAsync_HeldTagThatIsNotAStrongTag_IsRefusedBeforeAnythingIsSent(string tag, CancellationToken cancellationToken)
    {
        // Arrange
        var host = new ScriptedHost();
        using HostTransport transport = Transport(host);
        HostConnection connection = Connection(transport, new FixedHostTokens(Token));

        // Act
        Func<Task> act = () => connection.ReadAsync(Path, "text/markdown", tag, 1024, cancellationToken);

        // Assert
        await Assert.That(act).ThrowsExactly<ArgumentException>();
        await Assert.That(host.Requests).IsEmpty();
    }

    /// <summary>
    /// A POST without a body asks the host to issue something, so it is not sent again by itself after the connection
    /// was lost: the host may have issued it already.
    /// </summary>
    /// <param name="cancellationToken">Cancels the request when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C29")]
    public async Task PostAsync_ConnectionLostOnce_IsNotRepeated(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost().Fail(new HttpRequestException("The connection was reset.")).Answer(200, "{}");
        using HostTransport transport = Transport(host);
        HostConnection connection = Connection(transport, new FixedHostTokens(Token));

        // Act
        try
        {
            await connection.PostAsync(Path, Json, 1024, cancellationToken);
        }
        catch (HostUnavailableException)
        {
            // The connection that was lost is reported as for a write.
        }

        // Assert
        await Assert.That(host.Requests.Count).IsEqualTo(1);
    }

    /// <summary>
    /// A POST without a body is not sent again after a status that a read is repeated after.
    /// </summary>
    /// <param name="status">The transient status.</param>
    /// <param name="cancellationToken">Cancels the request when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C29")]
    [Arguments(502)]
    [Arguments(503)]
    [Arguments(504)]
    public async Task PostAsync_TransientStatus_IsNotRepeated(int status, CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost().Answer(status).Answer(200, "{}");
        using HostTransport transport = Transport(host);
        HostConnection connection = Connection(transport, new FixedHostTokens(Token));

        // Act
        HostAnswer answer = await connection.PostAsync(Path, Json, 1024, cancellationToken);

        // Assert
        await Assert.That((answer.Status, host.Requests.Count)).IsEqualTo((status, 1));
    }

    /// <summary>
    /// A refused token is renewed for a POST without a body as for every request: the host refused the request, so it
    /// issued nothing, and the request is sent once more with the new token and without a body.
    /// </summary>
    /// <param name="cancellationToken">Cancels the request when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C11")]
    public async Task PostAsync_RefusedTokenThatCanBeRenewed_RepeatsOnceWithTheNewToken(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost().Answer(401).Answer(200, "{}");
        using HostTransport transport = Transport(host);
        HostConnection connection = Connection(transport, new FixedHostTokens(Token, Renewed));

        // Act
        await connection.PostAsync(Path, Json, 1024, cancellationToken);

        // Assert
        await Assert.That(host.Requests.Select(request => (request.Method, request.Token ?? "", request.Body)))
            .IsEquivalentTo([("POST", Token, (string?)null), ("POST", Renewed, (string?)null)], CollectionOrdering.Matching);
    }

    /// <summary>
    /// When the renewed token is refused too, a POST without a body asks for a sign-in after the second request and is
    /// never sent a third time.
    /// </summary>
    /// <param name="cancellationToken">Cancels the request when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C11")]
    public async Task PostAsync_RenewedTokenRefusedToo_IsNeverSentAThirdTime(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost().Answer(401).Answer(401).Answer(200, "{}");
        using HostTransport transport = Transport(host);
        HostConnection connection = Connection(transport, new FixedHostTokens(Token, Renewed));

        // Act
        try
        {
            await connection.PostAsync(Path, Json, 1024, cancellationToken);
        }
        catch (HostSignInRequiredException)
        {
            // The person is asked to sign in again.
        }

        // Assert
        await Assert.That(host.Requests.Select(request => request.Token ?? "")).IsEquivalentTo([Token, Renewed], CollectionOrdering.Matching);
    }

    private static Task<HostAnswer> SendAsync(HostConnection connection, string method, CancellationToken cancellationToken) => method == "GET"
        ? connection.ReadAsync(Path, Json, 1024, cancellationToken)
        : connection.WriteAsync(new HttpMethod(method), Path, s_body, 1024, cancellationToken);

    private static HostTransport Transport(ScriptedHost host) => new(host, TimeSpan.FromSeconds(30));

    private static HostConnection Connection(HostTransport transport, IHostAccessTokens tokens) =>
        new(ConnectedIndex.Settings, transport, tokens);

    private sealed class UnseekableStream(byte[] bytes) : MemoryStream(bytes)
    {
        public override bool CanSeek => false;
    }

    private sealed class CountingHandler(HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        private int _requests;

        internal int Requests => Volatile.Read(ref _requests);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _requests);
            return base.SendAsync(request, cancellationToken);
        }
    }
}
