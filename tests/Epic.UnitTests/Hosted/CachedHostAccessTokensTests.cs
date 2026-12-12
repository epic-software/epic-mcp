using Epic.Infra.Hosted.Http;
using Epic.Infra.Hosted.SignIn;
using Epic.Infra.Hosted.SignIn.Cache;
using Epic.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Epic.UnitTests.Hosted;

/// <summary>
/// Checks the token source that local Epic runs with: it answers from the kept sign-in, renews it without the person
/// while the authorization server accepts the refresh token, and never asks anybody anything.
/// </summary>
public sealed class CachedHostAccessTokensTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 12, 9, 0, 0, TimeSpan.Zero);

    [Test]
    [EpicRequirement("REQ-C11")]
    public async Task CurrentAsync_NobodySignedIn_GivesNoTokenAndAsksNobody(CancellationToken cancellationToken)
    {
        // Arrange
        using var server = new TestAuthorizationServer();
        await using ServiceProvider services = server.Services(new MemoryHostTokenStore(), new StoppedClock(s_now));
        IHostAccessTokens tokens = services.GetRequiredService<IHostAccessTokens>();

        // Act
        string? token = await tokens.CurrentAsync(cancellationToken);

        // Assert
        await Assert.That((token, server.Requests.Count)).IsEqualTo((null, 0));
    }

    [Test]
    [EpicRequirement("REQ-C09")]
    [Arguments(61)]
    [Arguments(3600)]
    [Arguments(null)]
    public async Task CurrentAsync_AccessTokenStillValid_GivesItWithoutARequest(int? secondsLeft, CancellationToken cancellationToken)
    {
        // Arrange
        using var server = new TestAuthorizationServer();
        var store = new MemoryHostTokenStore { Tokens = TestAuthorizationServer.Issued(secondsLeft is { } left ? s_now.AddSeconds(left) : null) };
        await using ServiceProvider services = server.Services(store, new StoppedClock(s_now));
        IHostAccessTokens tokens = services.GetRequiredService<IHostAccessTokens>();

        // Act
        string? token = await tokens.CurrentAsync(cancellationToken);

        // Assert
        await Assert.That((token, server.Requests.Count)).IsEqualTo((TestAuthorizationServer.AccessToken, 0));
    }

    [Test]
    [EpicRequirement("REQ-C09")]
    [Arguments(60)]
    [Arguments(-3600)]
    public async Task CurrentAsync_AccessTokenExpiredOrAboutTo_RenewsItAtTheTokenEndpointAndKeepsTheNewSignIn(int secondsLeft,
        CancellationToken cancellationToken)
    {
        // Arrange
        using var server = new TestAuthorizationServer();
        var store = new MemoryHostTokenStore { Tokens = TestAuthorizationServer.Issued(s_now.AddSeconds(secondsLeft)) };
        await using ServiceProvider services = server.Services(store, new StoppedClock(s_now));
        IHostAccessTokens tokens = services.GetRequiredService<IHostAccessTokens>();

        // Act
        string? token = await tokens.CurrentAsync(cancellationToken);

        // Assert
        SignInRequest sent = server.Requests.Single();
        await Assert.That(token).IsEqualTo(TestAuthorizationServer.RenewedAccessToken);
        await Assert.That((sent.Method, sent.Address, sent.Token, sent.Form["grant_type"], sent.Form["refresh_token"], sent.Form["client_id"]))
            .IsEqualTo(("POST", TestAuthorizationServer.TokenAddress.AbsoluteUri, null, "refresh_token", TestAuthorizationServer.RefreshToken, "client-one"));
        await Assert.That(store.Tokens).IsEqualTo(TestAuthorizationServer.Issued(s_now.AddHours(1)) with
        {
            AccessToken = TestAuthorizationServer.RenewedAccessToken,
            RefreshToken = TestAuthorizationServer.RenewedRefreshToken
        });
    }

    [Test]
    [EpicRequirement("REQ-C09")]
    public async Task CurrentAsync_RenewalBringsNoNewRefreshToken_KeepsTheOneItHas(CancellationToken cancellationToken)
    {
        // Arrange
        using var server = new TestAuthorizationServer
        {
            TokenAnswer = () => TestAuthorizationServer.Json(200, TestAuthorizationServer.Grant(TestAuthorizationServer.RenewedAccessToken, null))
        };
        var store = new MemoryHostTokenStore { Tokens = TestAuthorizationServer.Issued(s_now) };
        await using ServiceProvider services = server.Services(store, new StoppedClock(s_now));
        IHostAccessTokens tokens = services.GetRequiredService<IHostAccessTokens>();

        // Act
        await tokens.CurrentAsync(cancellationToken);

        // Assert
        await Assert.That((store.Tokens?.AccessToken, store.Tokens?.RefreshToken))
            .IsEqualTo((TestAuthorizationServer.RenewedAccessToken, TestAuthorizationServer.RefreshToken));
    }

    [Test]
    [EpicRequirement("REQ-C11")]
    public async Task CurrentAsync_ExpiredWithoutARefreshToken_GivesNoTokenAndAsksNobody(CancellationToken cancellationToken)
    {
        // Arrange
        using var server = new TestAuthorizationServer();
        var store = new MemoryHostTokenStore { Tokens = TestAuthorizationServer.Issued(s_now.AddMinutes(-1), refreshToken: null) };
        await using ServiceProvider services = server.Services(store, new StoppedClock(s_now));
        IHostAccessTokens tokens = services.GetRequiredService<IHostAccessTokens>();

        // Act
        string? token = await tokens.CurrentAsync(cancellationToken);

        // Assert
        await Assert.That((token, server.Requests.Count)).IsEqualTo((null, 0));
    }

    [Test]
    [EpicRequirement("REQ-C11")]
    [Arguments(400)]
    [Arguments(401)]
    public async Task CurrentAsync_RefreshTokenRefused_GivesNoTokenAndRemovesTheSignIn(int status, CancellationToken cancellationToken)
    {
        // Arrange
        using var server = new TestAuthorizationServer { TokenAnswer = () => TestAuthorizationServer.Json(status, """{"error":"invalid_grant"}""") };
        var store = new MemoryHostTokenStore { Tokens = TestAuthorizationServer.Issued(s_now) };
        await using ServiceProvider services = server.Services(store, new StoppedClock(s_now));
        IHostAccessTokens tokens = services.GetRequiredService<IHostAccessTokens>();

        // Act
        string? token = await tokens.CurrentAsync(cancellationToken);

        // Assert
        await Assert.That((token, store.Tokens is null)).IsEqualTo((null, true));
    }

    [Test]
    [EpicRequirement("REQ-C04")]
    [Arguments("status 500")]
    [Arguments("no usable token")]
    [Arguments("no connection")]
    public async Task CurrentAsync_RenewalNeitherGrantedNorRefused_IsUnavailableWithNothingSentAndKeepsTheSignIn(string fault,
        CancellationToken cancellationToken)
    {
        // Arrange
        using var server = new TestAuthorizationServer
        {
            TokenAnswer = () => fault switch
            {
                "status 500" => TestAuthorizationServer.Json(500, "{}"),
                "no usable token" => TestAuthorizationServer.Json(200, """{"token_type":"Bearer"}"""),
                _ => throw new HttpRequestException(HttpRequestError.ConnectionError)
            }
        };
        HostTokens kept = TestAuthorizationServer.Issued(s_now);
        var store = new MemoryHostTokenStore { Tokens = kept };
        await using ServiceProvider services = server.Services(store, new StoppedClock(s_now));
        IHostAccessTokens tokens = services.GetRequiredService<IHostAccessTokens>();

        // Act
        Func<Task<string?>> act = () => tokens.CurrentAsync(cancellationToken).AsTask();

        // Assert
        HostUnavailableException failure = (await Assert.That(act).ThrowsExactly<HostUnavailableException>())!;
        await Assert.That((failure.Reason, failure.RequestMayHaveArrived, store.Tokens))
            .IsEqualTo((HostUnavailableReason.SignInUnavailable, false, kept));
    }

    [Test]
    [EpicRequirement("REQ-C09")]
    public async Task RenewAsync_HostRefusedTheKeptToken_RenewsIt(CancellationToken cancellationToken)
    {
        // Arrange
        using var server = new TestAuthorizationServer();
        var store = new MemoryHostTokenStore { Tokens = TestAuthorizationServer.Issued(s_now.AddHours(1)) };
        await using ServiceProvider services = server.Services(store, new StoppedClock(s_now));
        IHostAccessTokens tokens = services.GetRequiredService<IHostAccessTokens>();

        // Act
        string? token = await tokens.RenewAsync(TestAuthorizationServer.AccessToken, cancellationToken);

        // Assert
        await Assert.That((token, store.Tokens?.RefreshToken))
            .IsEqualTo((TestAuthorizationServer.RenewedAccessToken, TestAuthorizationServer.RenewedRefreshToken));
    }

    /// <summary>
    /// A refresh token is often valid once. Two local Epics of one person must not both spend it.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-C09")]
    public async Task RenewAsync_AnotherProcessRenewedWhileThisOneWaited_UsesThatSignInAndSpendsNoRefreshToken(CancellationToken cancellationToken)
    {
        // Arrange
        using var server = new TestAuthorizationServer();
        var store = new MemoryHostTokenStore { Tokens = TestAuthorizationServer.Issued(s_now.AddHours(1)) };
        store.WhileWaiting = () => store.Tokens = store.Tokens! with { AccessToken = "token-of-the-other-process", RefreshToken = "refresh-of-the-other-process" };
        await using ServiceProvider services = server.Services(store, new StoppedClock(s_now));
        IHostAccessTokens tokens = services.GetRequiredService<IHostAccessTokens>();

        // Act
        string? token = await tokens.RenewAsync(TestAuthorizationServer.AccessToken, cancellationToken);

        // Assert
        await Assert.That((token, server.Requests.Count)).IsEqualTo(("token-of-the-other-process", 0));
    }
}
