using System.Net;
using System.Text;
using Epic.Infra.Hosted.Http;
using Epic.Infra.Hosted.SignIn;
using Epic.Infra.Hosted.SignIn.Cache;
using Epic.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Epic.UnitTests.Hosted;

/// <summary>
/// Checks which answers of a token endpoint end the kept sign-in. Only an answer that refuses the refresh token does.
/// The same status from anything else leaves the sign-in as it is, so the person need not sign in again for a fault
/// that passes.
/// </summary>
public sealed class RenewalRefusalTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 12, 9, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// A proxy between this PC and the authorization server answers with a page of its own. That says nothing about
    /// the refresh token, so the renewal is unavailable now and succeeds when the proxy is out of the way.
    /// </summary>
    /// <param name="status">The status of the page.</param>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C04")]
    [Arguments(400)]
    [Arguments(401)]
    public async Task CurrentAsync_PageOfAnIntermediaryInsteadOfAnAnswer_KeepsTheSignInThatTheNextCallRenews(int status,
        CancellationToken cancellationToken)
    {
        // Arrange
        using var server = new TestAuthorizationServer { TokenAnswer = () => Page(status) };
        HostTokens kept = TestAuthorizationServer.Issued(s_now);
        using var store = new MemoryHostTokenStore { Tokens = kept };
        await using ServiceProvider services = server.Services(store, new StoppedClock(s_now));
        IHostAccessTokens tokens = services.GetRequiredService<IHostAccessTokens>();

        // Act
        Func<Task<HostAccess?>> act = () => tokens.CurrentAsync(cancellationToken).AsTask();

        // Assert
        HostUnavailableException failure = (await Assert.That(act).ThrowsExactly<HostUnavailableException>())!;
        await Assert.That((failure.Reason, store.Tokens)).IsEqualTo((HostUnavailableReason.SignInUnavailable, kept));
        server.TokenAnswer = null;
        await Assert.That((await tokens.CurrentAsync(cancellationToken))?.Token).IsEqualTo(TestAuthorizationServer.RenewedAccessToken);
    }

    /// <summary>
    /// An answer that names no error, or an error that is not about the refresh token, does not say that the refresh
    /// token is spent. A client that the authorization server refuses for a while is an example: once its registration
    /// is repaired, the kept sign-in works again.
    /// </summary>
    /// <param name="status">The status of the answer.</param>
    /// <param name="body">The body of the answer.</param>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C04")]
    [Arguments(400, "")]
    [Arguments(400, "{}")]
    [Arguments(400, "\"invalid_grant\"")]
    [Arguments(400, """{"error":["invalid_grant"]}""")]
    [Arguments(400, """{"error":"invalid_request","error_description":"invalid_grant"}""")]
    [Arguments(400, """{"error":"unauthorized_client"}""")]
    [Arguments(400, """{"error":"temporarily_unavailable"}""")]
    [Arguments(401, """{"error":"invalid_client"}""")]
    [Arguments(500, """{"error":"invalid_grant"}""")]
    public async Task CurrentAsync_AnswerThatDoesNotRefuseTheRefreshToken_IsSignInUnavailableAndKeepsTheSignIn(int status, string body,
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
    /// An authorization server can ask for a step that only the person can take: to sign in, to give consent, or another
    /// one such as a second factor. The refresh token does not work until then, so the person is asked to sign in.
    /// </summary>
    /// <param name="error">The error code of the answer.</param>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C11")]
    [Arguments("interaction_required")]
    [Arguments("login_required")]
    [Arguments("consent_required")]
    public async Task CurrentAsync_AuthorizationServerNeedsThePerson_GivesNoTokenAndRemovesTheSignIn(string error, CancellationToken cancellationToken)
    {
        // Arrange
        using var server = new TestAuthorizationServer { TokenAnswer = () => TestAuthorizationServer.Json(400, $$"""{"error":"{{error}}"}""") };
        using var store = new MemoryHostTokenStore { Tokens = TestAuthorizationServer.Issued(s_now) };
        await using ServiceProvider services = server.Services(store, new StoppedClock(s_now));
        IHostAccessTokens tokens = services.GetRequiredService<IHostAccessTokens>();

        // Act
        HostAccess? access = await tokens.CurrentAsync(cancellationToken);

        // Assert
        await Assert.That((access is null, store.Tokens is null)).IsEqualTo((true, true));
    }

    private static HttpResponseMessage Page(int status) => new((HttpStatusCode)status)
    {
        Content = new StringContent("<html><body><h1>Request blocked</h1><p>invalid_grant</p></body></html>", Encoding.UTF8, "text/html")
    };
}
