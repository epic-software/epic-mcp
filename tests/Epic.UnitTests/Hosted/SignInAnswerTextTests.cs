using System.Text.Json;
using Epic.Infra.Hosted.Http;
using Epic.Infra.Hosted.SignIn;
using Epic.Infra.Hosted.SignIn.Cache;
using Epic.Infra.Hosted.SignIn.Flow;
using Epic.Mcp.Host.Hosted;
using Epic.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Epic.UnitTests.Hosted;

/// <summary>
/// Checks that no text of a host or an authorization server reaches the terminal, a log or an exception of a sign-in.
/// Such a server can repeat what it was sent, so the person reads words of local Epic instead.
/// </summary>
public sealed class SignInAnswerTextTests
{
    private const string Path = "/api/index/catalog";
    private static readonly string[] s_signIn = ["sign-in", "--host", "https://epic.test", "--client-id", "client-one"];
    private static readonly RunningProgram s_program = RunningProgram.Of(@"C:\Users\person\AppData\Local\EpicMcp\current\Epic.Mcp.Host.exe",
        @"C:\Users\person\AppData\Local\EpicMcp\current\");
    private static readonly DateTimeOffset s_now = new(2026, 12, 12, 9, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan s_wait = TimeSpan.FromSeconds(20);

    /// <summary>
    /// The token endpoint refuses the code and repeats the code or the verifier that it was sent, as the error code or
    /// inside its description.
    /// </summary>
    /// <param name="member">The member of the answer that repeats the value.</param>
    /// <param name="sent">The field of the request that is repeated.</param>
    /// <param name="cancellationToken">Cancels the command when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C08")]
    [Arguments("error", "code")]
    [Arguments("error", "code_verifier")]
    [Arguments("error_description", "code")]
    [Arguments("error_description", "code_verifier")]
    public async Task RunAsync_TokenEndpointRepeatsWhatItWasSent_PrintsNoneOfIt(string member, string sent, CancellationToken cancellationToken)
    {
        // Arrange
        using var server = new TestAuthorizationServer();
        string repeated = "";
        server.TokenAnswer = () =>
        {
            repeated = server.Requests[^1].Form[sent];
            return TestAuthorizationServer.Json(400, member == "error"
                ? $$"""{"error":"{{repeated}}"}"""
                : $$"""{"error":"invalid_grant","error_description":"The value {{repeated}} is not valid."}""");
        };
        using var store = new MemoryHostTokenStore();
        using var output = new StringWriter();
        using var errors = new StringWriter();

        // Act
        int exitCode = await HostedCommand.RunAsync(s_signIn, s_program, _ => null, output, errors, server.Browser(), Replace(server, store),
            cancellationToken);

        // Assert
        await Assert.That((exitCode, repeated.Length > 0, store.Tokens)).IsEqualTo((1, true, null));
        await Assert.That($"{errors}").Contains("refused the sign-in (status 400): ").And.DoesNotContain(repeated);
        await Assert.That($"{output}").DoesNotContain(repeated);
    }

    /// <summary>
    /// The sign-in page sends the browser back with a refusal that repeats the state of the sign-in, or the code that it
    /// gave, as the error code or inside its description.
    /// </summary>
    /// <param name="member">The parameter of the answer that repeats the value.</param>
    /// <param name="sent">The parameter whose value is repeated.</param>
    /// <param name="cancellationToken">Cancels the command when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C08")]
    [Arguments("error", "code")]
    [Arguments("error", "state")]
    [Arguments("error_description", "code")]
    [Arguments("error_description", "state")]
    public async Task RunAsync_SignInPageRepeatsAValueOfTheSignIn_PrintsNoneOfIt(string member, string sent, CancellationToken cancellationToken)
    {
        // Arrange
        using var server = new TestAuthorizationServer();
        string repeated = "";
        Action<Uri> browser = server.Browser(answer =>
        {
            repeated = answer[sent];
            answer["error"] = member == "error" ? repeated : "access_denied";
            answer["error_description"] = member == "error" ? "" : $"The value {repeated} is not valid.";
        });
        using var store = new MemoryHostTokenStore();
        using var errors = new StringWriter();

        // Act
        int exitCode = await HostedCommand.RunAsync(s_signIn, s_program, _ => null, TextWriter.Null, errors, browser, Replace(server, store),
            cancellationToken);

        // Assert
        await Assert.That((exitCode, repeated.Length > 0, store.Tokens)).IsEqualTo((1, true, null));
        await Assert.That($"{errors}").Contains("The sign-in page refused the sign-in: ").And.DoesNotContain(repeated);
    }

    /// <summary>
    /// The host was sent access tokens before. It names an authorization server whose address holds one, and that server
    /// publishes nothing. The person reads which server it is and no other part of the address.
    /// </summary>
    /// <param name="address">The address that the host names.</param>
    /// <param name="shown">What the person reads of it.</param>
    /// <param name="cancellationToken">Cancels the sign-in when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C08")]
    [Arguments("https://login.test/" + TestAuthorizationServer.AccessToken, "The authorization server https://login.test publishes no metadata")]
    [Arguments("https://person:" + TestAuthorizationServer.AccessToken + "@login.test/", "The authorization server https://login.test publishes no metadata")]
    [Arguments("https://login.test:8443/" + TestAuthorizationServer.AccessToken, "The authorization server https://login.test:8443 publishes no metadata")]
    public async Task SignInAsync_AddressOfTheAuthorizationServerHoldsAToken_NamesOnlyTheServer(string address, string shown,
        CancellationToken cancellationToken)
    {
        // Arrange
        using var server = new TestAuthorizationServer { AuthorizationServers = [address] };
        using var store = new MemoryHostTokenStore();
        await using ServiceProvider services = server.Services(store);
        HostSignIn signIn = services.GetRequiredService<HostSignIn>();

        // Act
        Func<Task> act = () => signIn.SignInAsync(Path, server.Browser(), s_wait, cancellationToken);

        // Assert
        HostSignInException failure = (await Assert.That(act).ThrowsExactly<HostSignInException>())!;
        await Assert.That(failure.Message).Contains(shown);
        await Assert.That($"{failure}").DoesNotContain(TestAuthorizationServer.AccessToken);
    }

    /// <summary>
    /// The token endpoint does not renew the sign-in and repeats the refresh token. The call reports the sign-in as
    /// unavailable, and neither that report nor the failure behind it, which a log writes, holds the token.
    /// </summary>
    /// <param name="status">The status of the answer.</param>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C08")]
    [Arguments(400)]
    [Arguments(500)]
    public async Task CurrentAsync_RenewalAnswerRepeatsTheRefreshToken_LeavesItOutOfTheWholeFailure(int status, CancellationToken cancellationToken)
    {
        // Arrange
        using var server = new TestAuthorizationServer
        {
            TokenAnswer = () => TestAuthorizationServer.Json(status,
                $$"""{"error":"{{TestAuthorizationServer.RefreshToken}}","error_description":"{{TestAuthorizationServer.RefreshToken}}"}""")
        };
        using var store = new MemoryHostTokenStore { Tokens = TestAuthorizationServer.Issued(s_now) };
        await using ServiceProvider services = server.Services(store, new StoppedClock(s_now));
        IHostAccessTokens tokens = services.GetRequiredService<IHostAccessTokens>();

        // Act
        Func<Task<HostAccess?>> act = () => tokens.CurrentAsync(cancellationToken).AsTask();

        // Assert
        HostUnavailableException failure = (await Assert.That(act).ThrowsExactly<HostUnavailableException>())!;
        await Assert.That($"{failure}").Contains($"status {status}").And.DoesNotContain(TestAuthorizationServer.RefreshToken);
    }

    /// <summary>
    /// A code that the standards define is said in words of local Epic, with the code, so that the person can look it up
    /// or give it to the operator of the host.
    /// </summary>
    /// <param name="error">The error code.</param>
    /// <param name="words">What the person reads.</param>
    [Test]
    [EpicRequirement("REQ-C10")]
    [Arguments("access_denied", "access was denied")]
    [Arguments("invalid_grant", "Start the sign-in again")]
    [Arguments("invalid_client", "does not accept the client ID")]
    [Arguments("invalid_scope", "the access that the host asks for")]
    [Arguments("temporarily_unavailable", "Try again later")]
    public async Task Of_CodeOfTheStandards_SaysItInWordsWithTheCode(string error, string words)
    {
        // Act
        string reason = RefusalWords.Of(error);

        // Assert
        await Assert.That(reason).Contains(words).And.Contains($"({error})");
    }

    /// <summary>
    /// Any other code can be anything, also one that only looks like a known one.
    /// </summary>
    /// <param name="error">The error code.</param>
    [Test]
    [EpicRequirement("REQ-C08")]
    [Arguments("ACCESS_DENIED")]
    [Arguments("access_denied ")]
    [Arguments("access_denied\u001b[2J")]
    [Arguments("issued-code-one")]
    public async Task Of_AnyOtherCode_SaysThatItIsNotKnownWithoutTheCode(string error)
    {
        // Act
        string reason = RefusalWords.Of(error);

        // Assert
        await Assert.That(reason).Contains("does not know").And.DoesNotContain(error);
    }

    /// <summary>
    /// A record prints its members. The body of a token answer is one of them here, so its text form leaves it out.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-C08")]
    public async Task ToString_AnswerWithTokens_HoldsNoToken()
    {
        // Arrange
        using var body = JsonDocument.Parse(
            TestAuthorizationServer.Grant(TestAuthorizationServer.AccessToken, TestAuthorizationServer.RefreshToken));
        var answer = new SignInAnswer(200, null, body.RootElement);

        // Act
        string text = $"{answer}";

        // Assert
        await Assert.That(text).Contains("status 200").And.DoesNotContain(TestAuthorizationServer.AccessToken)
            .And.DoesNotContain(TestAuthorizationServer.RefreshToken);
    }

    private static Action<IServiceCollection> Replace(TestAuthorizationServer server, IHostTokenStore store) => services =>
    {
        services.AddSingleton(new HostTransport(server, TimeSpan.FromSeconds(30)));
        services.AddSingleton(store);
    };
}
