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
public sealed class CachedHostAccessTokensTests : IDisposable
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 12, 9, 0, 0, TimeSpan.Zero);
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("epic-sign-in-");

    /// <summary>
    /// Removes the folder of the test.
    /// </summary>
    public void Dispose() => _directory.Delete(recursive: true);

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

    /// <summary>
    /// The authorization server renewed the sign-in, but another program keeps the file open, so the renewed sign-in
    /// cannot be written. The call reports the sign-in as unavailable, which a tool reports as unavailable. No file
    /// error reaches the caller.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-C25")]
    public async Task CurrentAsync_RenewedSignInCannotBeWritten_IsKeptSignInUnavailable(CancellationToken cancellationToken)
    {
        // Arrange
        Skip.Unless(OperatingSystem.IsWindows(), "The sign-in is protected with the data protection of a Windows account.");
        using var server = new TestAuthorizationServer();
        var store = new ProtectedHostTokenStore(ConnectedIndex.Settings, _directory.FullName, new NoWaitClock());
        await store.WriteAsync(TestAuthorizationServer.Issued(s_now));
        await using var reader = new FileStream(_directory.GetFiles("*.signin").Single().FullName, FileMode.Open, FileAccess.Read, FileShare.Read);
        await using ServiceProvider services = server.Services(store, new StoppedClock(s_now));
        IHostAccessTokens tokens = services.GetRequiredService<IHostAccessTokens>();

        // Act
        Func<Task<string?>> act = () => tokens.CurrentAsync(cancellationToken).AsTask();

        // Assert
        HostUnavailableException failure = (await Assert.That(act).ThrowsExactly<HostUnavailableException>())!;
        await Assert.That((failure.Reason, failure.RequestMayHaveArrived)).IsEqualTo((HostUnavailableReason.KeptSignInUnavailable, false));
    }

    /// <summary>
    /// The call that started a renewal is cancelled while the authorization server answers it. The server has spent the
    /// old refresh token by then, so the renewal goes on and keeps the new one: the next call needs no sign-in.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-C25")]
    public async Task CurrentAsync_CallerStopsWhileTheRefreshIsAtTheServer_KeepsTheRenewedSignIn(CancellationToken cancellationToken)
    {
        // Arrange
        using var server = new TestAuthorizationServer();
        var store = new MemoryHostTokenStore { Tokens = TestAuthorizationServer.Issued(s_now) };
        await using ServiceProvider services = server.Services(store, new StoppedClock(s_now));
        IHostAccessTokens tokens = services.GetRequiredService<IHostAccessTokens>();
        using var stop = new CancellationTokenSource();
        var callerStopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        server.BeforeTokenAnswer = async _ =>
        {
            await stop.CancelAsync();
            await callerStopped.Task;
        };

        // Act
        Task<string?> call = tokens.CurrentAsync(stop.Token).AsTask();
        await call.ContinueWith(static _ => { }, cancellationToken, TaskContinuationOptions.None, TaskScheduler.Default)
            .WaitAsync(TimeSpan.FromSeconds(20), cancellationToken);
        callerStopped.SetResult();
        using (await store.LockAsync(cancellationToken))
        {
            // The renewal is done once it released the lock.
        }

        // Assert
        await Assert.That((call.IsCanceled, store.Tokens?.RefreshToken)).IsEqualTo((true, TestAuthorizationServer.RenewedRefreshToken));
    }

    /// <summary>
    /// A renewal that the authorization server does not answer within its budget stops, so it frees the lock before a
    /// sign-in, a sign-out or another renewal that waits for it gives up. The kept sign-in stays.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-C25")]
    [Timeout(20_000)]
    public async Task CurrentAsync_AuthorizationServerDoesNotAnswerWithinTheRenewalBudget_IsSignInUnavailableAndKeepsTheSignIn(
        CancellationToken cancellationToken)
    {
        // Arrange
        using var server = new TestAuthorizationServer { BeforeTokenAnswer = answer => Task.Delay(Timeout.InfiniteTimeSpan, answer) };
        HostTokens kept = TestAuthorizationServer.Issued(s_now);
        var store = new MemoryHostTokenStore { Tokens = kept };
        await using ServiceProvider services = server.Services(store, new NoWaitClock());
        IHostAccessTokens tokens = services.GetRequiredService<IHostAccessTokens>();

        // Act
        Func<Task<string?>> act = () => tokens.CurrentAsync(cancellationToken).AsTask();

        // Assert
        HostUnavailableException failure = (await Assert.That(act).ThrowsExactly<HostUnavailableException>())!;
        await Assert.That((failure.Reason, store.Tokens)).IsEqualTo((HostUnavailableReason.SignInUnavailable, kept));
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
