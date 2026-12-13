using System.Net;
using Epic.Infra.Hosted.Http;
using Epic.Infra.Hosted.SignIn;
using Epic.Infra.Hosted.SignIn.Cache;
using Epic.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Epic.UnitTests.Hosted;

/// <summary>
/// Checks what becomes of an answer that is JSON by its grammar and still holds text that is no Unicode, such as half
/// of a surrogate pair. The parser accepts it, and reading the text fails. The person gets the report of a sign-in
/// that did not complete, and a kept sign-in stays.
/// </summary>
public sealed class UnreadableSignInAnswerTests
{
    private const string Path = "/api/index/catalog";

    // Half of a surrogate pair, as JSON writes it. It stands for no character.
    private const string Half = """\ud800""";
    private static readonly DateTimeOffset s_now = new(2026, 12, 12, 9, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan s_wait = TimeSpan.FromSeconds(20);

    /// <summary>
    /// The token endpoint answers a renewal with text that cannot be read, in a value or in the name of a member.
    /// </summary>
    /// <param name="status">The status of the answer.</param>
    /// <param name="body">The body of the answer.</param>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C04")]
    [Arguments(200, $$"""{"token_type":"Bearer","access_token":"{{Half}}"}""")]
    [Arguments(200, $$"""{"token_type":"{{Half}}","access_token":"access"}""")]
    [Arguments(200, $$"""{"token_type":"Bearer","access_token":"access","refresh_token":"{{Half}}"}""")]
    [Arguments(200, $$"""{"token_type":"Bearer","access_token":"access","expires_in":"{{Half}}"}""")]
    [Arguments(200, $$"""{"token_type":"Bearer","access_token":"access","{{Half}}_of_a_long_name":1}""")]
    [Arguments(400, $$"""{"error":"{{Half}}"}""")]
    public async Task CurrentAsync_RenewalAnswerHoldsTextThatIsNoUnicode_IsSignInUnavailableAndKeepsTheSignIn(int status, string body,
        CancellationToken cancellationToken)
    {
        // Arrange
        using var server = new TestAuthorizationServer { TokenAnswer = () => TestAuthorizationServer.Json(status, body) };
        HostTokens kept = TestAuthorizationServer.Issued(s_now);
        using var store = new MemoryHostTokenStore { Tokens = kept };
        await using ServiceProvider services = server.Services(store, new StoppedClock(s_now));
        IHostAccessTokens tokens = services.GetRequiredService<IHostAccessTokens>();

        // Act
        Func<Task<HostAccess?>> act = () => tokens.CurrentAsync(cancellationToken).AsTask();

        // Assert
        HostUnavailableException failure = (await Assert.That(act).ThrowsExactly<HostUnavailableException>())!;
        await Assert.That((failure.Reason, store.Tokens)).IsEqualTo((HostUnavailableReason.SignInUnavailable, kept));
    }

    /// <summary>
    /// A byte that UTF-8 does not have fails at the same place as half of a surrogate pair.
    /// </summary>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C04")]
    public async Task CurrentAsync_RenewalAnswerIsNotUtf8_IsSignInUnavailableAndKeepsTheSignIn(CancellationToken cancellationToken)
    {
        // Arrange
        byte[] body = [.. """{"token_type":"Bearer","access_token":"""u8, (byte)'"', 0xFF, (byte)'"', (byte)'}'];
        using var server = new TestAuthorizationServer
        {
            TokenAnswer = () => new(HttpStatusCode.OK) { Content = new ByteArrayContent(body) }
        };
        HostTokens kept = TestAuthorizationServer.Issued(s_now);
        using var store = new MemoryHostTokenStore { Tokens = kept };
        await using ServiceProvider services = server.Services(store, new StoppedClock(s_now));
        IHostAccessTokens tokens = services.GetRequiredService<IHostAccessTokens>();

        // Act
        Func<Task<HostAccess?>> act = () => tokens.CurrentAsync(cancellationToken).AsTask();

        // Assert
        HostUnavailableException failure = (await Assert.That(act).ThrowsExactly<HostUnavailableException>())!;
        await Assert.That((failure.Reason, store.Tokens)).IsEqualTo((HostUnavailableReason.SignInUnavailable, kept));
    }

    /// <summary>
    /// The token endpoint answers the code of a sign-in with text that cannot be read. The sign-in command catches this
    /// report and prints its message.
    /// </summary>
    /// <param name="status">The status of the answer.</param>
    /// <param name="body">The body of the answer.</param>
    /// <param name="cancellationToken">Cancels the sign-in when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C10")]
    [Arguments(200, $$"""{"token_type":"Bearer","access_token":"{{Half}}"}""")]
    [Arguments(400, $$"""{"error":"invalid_grant","error_description":"{{Half}}"}""")]
    public async Task SignInAsync_TokenAnswerHoldsTextThatIsNoUnicode_ReportsItWithTheStatusAndKeepsNothing(int status, string body,
        CancellationToken cancellationToken)
    {
        // Arrange
        using var server = new TestAuthorizationServer { TokenAnswer = () => TestAuthorizationServer.Json(status, body) };
        using var store = new MemoryHostTokenStore();
        await using ServiceProvider services = server.Services(store);
        HostSignIn signIn = services.GetRequiredService<HostSignIn>();

        // Act
        Func<Task> act = () => signIn.SignInAsync(Path, server.Browser(), s_wait, cancellationToken);

        // Assert
        HostSignInException failure = (await Assert.That(act).ThrowsExactly<HostSignInException>())!;
        await Assert.That(failure.Message).Contains($"status {status}");
        await Assert.That(store.Tokens).IsNull();
    }

    /// <summary>
    /// The metadata of the host or of its authorization server holds text that cannot be read, as a value or inside a
    /// list. The sign-in ends before the person sees a page.
    /// </summary>
    /// <param name="member">The member of the metadata that holds the text.</param>
    /// <param name="cancellationToken">Cancels the sign-in when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C10")]
    [Arguments("resource")]
    [Arguments("authorization_servers")]
    [Arguments("scopes_supported")]
    [Arguments("issuer")]
    [Arguments("code_challenge_methods_supported")]
    public async Task SignInAsync_MetadataHoldsTextThatIsNoUnicode_EndsTheSignInBeforeASignInPageOpens(string member,
        CancellationToken cancellationToken)
    {
        // Arrange
        using var server = new TestAuthorizationServer();
        switch (member)
        {
            case "resource": server.Resource = Half; break;
            case "authorization_servers": server.AuthorizationServers = [Half]; break;
            case "scopes_supported": server.Scopes = [Half]; break;
            case "issuer": server.StatedIssuer = Half; break;
            default: server.ProofKeyMethods = [Half]; break;
        }

        using var store = new MemoryHostTokenStore();
        await using ServiceProvider services = server.Services(store);
        HostSignIn signIn = services.GetRequiredService<HostSignIn>();
        int opened = 0;

        // Act
        Func<Task> act = () => signIn.SignInAsync(Path, _ => opened++, s_wait, cancellationToken);

        // Assert
        await Assert.That(act).ThrowsExactly<HostSignInException>();
        await Assert.That((opened, store.Tokens)).IsEqualTo((0, null));
    }
}
