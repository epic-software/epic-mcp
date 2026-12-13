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
        using var store = new MemoryHostTokenStore();
        await using ServiceProvider services = server.Services(store, new StoppedClock(s_now));
        IHostAccessTokens tokens = services.GetRequiredService<IHostAccessTokens>();

        // Act
        string? token = (await tokens.CurrentAsync(cancellationToken))?.Token;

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
        using var store = new MemoryHostTokenStore { Tokens = TestAuthorizationServer.Issued(secondsLeft is { } left ? s_now.AddSeconds(left) : null) };
        await using ServiceProvider services = server.Services(store, new StoppedClock(s_now));
        IHostAccessTokens tokens = services.GetRequiredService<IHostAccessTokens>();

        // Act
        string? token = (await tokens.CurrentAsync(cancellationToken))?.Token;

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
        using var store = new MemoryHostTokenStore { Tokens = TestAuthorizationServer.Issued(s_now.AddSeconds(secondsLeft)) };
        await using ServiceProvider services = server.Services(store, new StoppedClock(s_now));
        IHostAccessTokens tokens = services.GetRequiredService<IHostAccessTokens>();

        // Act
        string? token = (await tokens.CurrentAsync(cancellationToken))?.Token;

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
        using var store = new MemoryHostTokenStore { Tokens = TestAuthorizationServer.Issued(s_now) };
        await using ServiceProvider services = server.Services(store, new StoppedClock(s_now));
        IHostAccessTokens tokens = services.GetRequiredService<IHostAccessTokens>();

        // Act
        await tokens.CurrentAsync(cancellationToken);

        // Assert
        await Assert.That((store.Tokens?.AccessToken, store.Tokens?.RefreshToken))
            .IsEqualTo((TestAuthorizationServer.RenewedAccessToken, TestAuthorizationServer.RefreshToken));
    }

    /// <summary>
    /// Without a refresh token nothing renews the access token, so an early renewal gains nothing. The token is given
    /// for as long as the authorization server said it is valid, also when that is a minute in all.
    /// </summary>
    /// <param name="secondsLeft">How long the kept access token is still valid.</param>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C09")]
    [Arguments(60)]
    [Arguments(30)]
    [Arguments(1)]
    public async Task CurrentAsync_AboutToExpireWithoutARefreshToken_GivesTheTokenUntilItExpires(int secondsLeft,
        CancellationToken cancellationToken)
    {
        // Arrange
        using var server = new TestAuthorizationServer();
        using var store = new MemoryHostTokenStore { Tokens = TestAuthorizationServer.Issued(s_now.AddSeconds(secondsLeft), refreshToken: null) };
        await using ServiceProvider services = server.Services(store, new StoppedClock(s_now));
        IHostAccessTokens tokens = services.GetRequiredService<IHostAccessTokens>();

        // Act
        string? token = (await tokens.CurrentAsync(cancellationToken))?.Token;

        // Assert
        await Assert.That((token, server.Requests.Count)).IsEqualTo((TestAuthorizationServer.AccessToken, 0));
    }

    [Test]
    [EpicRequirement("REQ-C11")]
    [Arguments(0)]
    [Arguments(-60)]
    public async Task CurrentAsync_ExpiredWithoutARefreshToken_GivesNoTokenAndAsksNobody(int secondsLeft, CancellationToken cancellationToken)
    {
        // Arrange
        using var server = new TestAuthorizationServer();
        using var store = new MemoryHostTokenStore { Tokens = TestAuthorizationServer.Issued(s_now.AddSeconds(secondsLeft), refreshToken: null) };
        await using ServiceProvider services = server.Services(store, new StoppedClock(s_now));
        IHostAccessTokens tokens = services.GetRequiredService<IHostAccessTokens>();

        // Act
        string? token = (await tokens.CurrentAsync(cancellationToken))?.Token;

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
        using var store = new MemoryHostTokenStore { Tokens = TestAuthorizationServer.Issued(s_now) };
        await using ServiceProvider services = server.Services(store, new StoppedClock(s_now));
        IHostAccessTokens tokens = services.GetRequiredService<IHostAccessTokens>();

        // Act
        string? token = (await tokens.CurrentAsync(cancellationToken))?.Token;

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
        using var store = new MemoryHostTokenStore { Tokens = kept };
        await using ServiceProvider services = server.Services(store, new StoppedClock(s_now));
        IHostAccessTokens tokens = services.GetRequiredService<IHostAccessTokens>();

        // Act
        Func<Task<HostAccess?>> act = () => tokens.CurrentAsync(cancellationToken).AsTask();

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
        Func<Task<HostAccess?>> act = () => tokens.CurrentAsync(cancellationToken).AsTask();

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
        using var store = new MemoryHostTokenStore { Tokens = TestAuthorizationServer.Issued(s_now) };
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
        Task<HostAccess?> call = tokens.CurrentAsync(stop.Token).AsTask();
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
        using var store = new MemoryHostTokenStore { Tokens = kept };
        await using ServiceProvider services = server.Services(store, new NoWaitClock());
        IHostAccessTokens tokens = services.GetRequiredService<IHostAccessTokens>();

        // Act
        Func<Task<HostAccess?>> act = () => tokens.CurrentAsync(cancellationToken).AsTask();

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
        using var store = new MemoryHostTokenStore { Tokens = TestAuthorizationServer.Issued(s_now.AddHours(1)) };
        await using ServiceProvider services = server.Services(store, new StoppedClock(s_now));
        IHostAccessTokens tokens = services.GetRequiredService<IHostAccessTokens>();

        // Act
        string? token = (await tokens.RenewAsync(Refused(), cancellationToken))?.Token;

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
        using var store = new MemoryHostTokenStore { Tokens = TestAuthorizationServer.Issued(s_now.AddHours(1)) };
        store.WhileWaiting = () => store.Tokens = store.Tokens! with { AccessToken = "token-of-the-other-process", RefreshToken = "refresh-of-the-other-process" };
        await using ServiceProvider services = server.Services(store, new StoppedClock(s_now));
        IHostAccessTokens tokens = services.GetRequiredService<IHostAccessTokens>();

        // Act
        string? token = (await tokens.RenewAsync(Refused(), cancellationToken))?.Token;

        // Assert
        await Assert.That((token, server.Requests.Count)).IsEqualTo(("token-of-the-other-process", 0));
    }

    /// <summary>
    /// The authorization server answers the renewal with the token that the host just refused. Its answer is kept,
    /// because it may have replaced the refresh token with it, and no token is given: the host would refuse the same
    /// one again.
    /// </summary>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C11")]
    public async Task RenewAsync_AuthorizationServerGivesTheRefusedTokenAgain_KeepsItsAnswerAndGivesNoToken(CancellationToken cancellationToken)
    {
        // Arrange
        using var server = new TestAuthorizationServer
        {
            TokenAnswer = () => TestAuthorizationServer.Json(200,
                TestAuthorizationServer.Grant(TestAuthorizationServer.AccessToken, TestAuthorizationServer.RenewedRefreshToken))
        };
        using var store = new MemoryHostTokenStore { Tokens = TestAuthorizationServer.Issued(s_now.AddMinutes(10)) };
        await using ServiceProvider services = server.Services(store, new StoppedClock(s_now));
        IHostAccessTokens tokens = services.GetRequiredService<IHostAccessTokens>();

        // Act
        HostAccess? access = await tokens.RenewAsync(Refused(), cancellationToken);

        // Assert
        await Assert.That((access is null, server.Requests.Count)).IsEqualTo((true, 1));
        await Assert.That(store.Tokens).IsEqualTo(TestAuthorizationServer.Issued(s_now.AddHours(1)) with
        {
            RefreshToken = TestAuthorizationServer.RenewedRefreshToken
        });
    }

    /// <summary>
    /// Before a token expires nothing was refused. When the authorization server then answers the renewal with the
    /// same token and a later expiry, that token is the one to send.
    /// </summary>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C09")]
    public async Task CurrentAsync_RenewalBeforeTheExpiryGivesTheSameTokenAgain_GivesThatToken(CancellationToken cancellationToken)
    {
        // Arrange
        using var server = new TestAuthorizationServer
        {
            TokenAnswer = () => TestAuthorizationServer.Json(200,
                TestAuthorizationServer.Grant(TestAuthorizationServer.AccessToken, TestAuthorizationServer.RenewedRefreshToken))
        };
        using var store = new MemoryHostTokenStore { Tokens = TestAuthorizationServer.Issued(s_now) };
        await using ServiceProvider services = server.Services(store, new StoppedClock(s_now));
        IHostAccessTokens tokens = services.GetRequiredService<IHostAccessTokens>();

        // Act
        HostAccess? access = await tokens.CurrentAsync(cancellationToken);

        // Assert
        await Assert.That((access?.Token, store.Tokens?.RefreshToken, store.Tokens?.ExpiresAt))
            .IsEqualTo((TestAuthorizationServer.AccessToken, TestAuthorizationServer.RenewedRefreshToken, s_now.AddHours(1)));
    }

    /// <summary>
    /// A token comes with the name of its sign-in, and a renewal keeps that name: it is the same sign-in with new
    /// tokens.
    /// </summary>
    /// <param name="secondsLeft">How long the kept access token is still valid.</param>
    /// <param name="expected">The token that is given.</param>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C11")]
    [Arguments(3600, TestAuthorizationServer.AccessToken)]
    [Arguments(0, TestAuthorizationServer.RenewedAccessToken)]
    public async Task CurrentAsync_SignedIn_GivesTheTokenWithTheNameOfItsSignIn(int secondsLeft, string expected, CancellationToken cancellationToken)
    {
        // Arrange
        using var server = new TestAuthorizationServer();
        using var store = new MemoryHostTokenStore { Tokens = TestAuthorizationServer.Issued(s_now.AddSeconds(secondsLeft)) };
        await using ServiceProvider services = server.Services(store, new StoppedClock(s_now));
        IHostAccessTokens tokens = services.GetRequiredService<IHostAccessTokens>();

        // Act
        HostAccess? access = await tokens.CurrentAsync(cancellationToken);

        // Assert
        await Assert.That((access?.Token, access?.SignIn, store.Tokens?.SignIn))
            .IsEqualTo((expected, TestAuthorizationServer.SignIn, TestAuthorizationServer.SignIn));
    }

    /// <summary>
    /// The person signed in again, as the same account or as another one, since the refused token was given. That
    /// token belongs to the earlier sign-in, so the new one gives no token in its place and keeps its refresh token,
    /// also when its own access token is about to expire.
    /// </summary>
    /// <param name="secondsLeft">How long the access token of the new sign-in is still valid.</param>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C11")]
    [Arguments(3600)]
    [Arguments(0)]
    public async Task RenewAsync_PersonSignedInAgainSinceTheRefusedTokenWasGiven_ReportsTheChangeAndSpendsNoRefreshToken(int secondsLeft,
        CancellationToken cancellationToken)
    {
        // Arrange
        using var server = new TestAuthorizationServer();
        HostTokens newSignIn = NewSignIn(s_now.AddSeconds(secondsLeft));
        using var store = new MemoryHostTokenStore { Tokens = newSignIn };
        await using ServiceProvider services = server.Services(store, new StoppedClock(s_now));
        IHostAccessTokens tokens = services.GetRequiredService<IHostAccessTokens>();

        // Act
        Func<Task<HostAccess?>> act = () => tokens.RenewAsync(Refused(), cancellationToken).AsTask();

        // Assert
        HostUnavailableException failure = (await Assert.That(act).ThrowsExactly<HostUnavailableException>())!;
        await Assert.That((failure.Reason, failure.RequestMayHaveArrived, server.Requests.Count, store.Tokens))
            .IsEqualTo((HostUnavailableReason.SignInChanged, false, 0, newSignIn));
    }

    /// <summary>
    /// The kept token is about to expire, so the first token of a request waits for the lock to renew it. The person
    /// signs in again in that time, as the same account or as another one. The request was started as the earlier
    /// sign-in, so the new one gives it no token and keeps its refresh token.
    /// </summary>
    /// <param name="secondsLeft">How long the access token of the new sign-in is still valid.</param>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C11")]
    [Arguments(3600)]
    [Arguments(0)]
    public async Task CurrentAsync_PersonSignedInAgainWhileTheRenewalWaited_ReportsTheChangeAndSpendsNoRefreshToken(int secondsLeft,
        CancellationToken cancellationToken)
    {
        // Arrange
        using var server = new TestAuthorizationServer();
        HostTokens newSignIn = NewSignIn(s_now.AddSeconds(secondsLeft));
        using var store = new MemoryHostTokenStore { Tokens = TestAuthorizationServer.Issued(s_now) };
        store.WhileWaiting = () => store.Tokens = newSignIn;
        await using ServiceProvider services = server.Services(store, new StoppedClock(s_now));
        IHostAccessTokens tokens = services.GetRequiredService<IHostAccessTokens>();

        // Act
        Func<Task<HostAccess?>> act = () => tokens.CurrentAsync(cancellationToken).AsTask();

        // Assert
        HostUnavailableException failure = (await Assert.That(act).ThrowsExactly<HostUnavailableException>())!;
        await Assert.That((failure.Reason, failure.RequestMayHaveArrived, server.Requests.Count, store.Tokens))
            .IsEqualTo((HostUnavailableReason.SignInChanged, false, 0, newSignIn));
    }

    /// <summary>
    /// The sign-in command is a process of its own. It holds the lock of the kept sign-in while a running local Epic
    /// asks for the first token of a request, and it keeps the sign-in of another person before it lets go. Both use the
    /// file on disk, as they do on a PC.
    /// </summary>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C11")]
    public async Task CurrentAsync_AnotherProcessKeepsANewSignInWhileTheRenewalWaits_ReportsTheChange(CancellationToken cancellationToken)
    {
        // Arrange
        Skip.Unless(OperatingSystem.IsWindows(), "The sign-in is protected with the data protection of a Windows account.");
        using var server = new TestAuthorizationServer();
        var store = new ProtectedHostTokenStore(ConnectedIndex.Settings, _directory.FullName, TimeProvider.System);
        await store.WriteAsync(TestAuthorizationServer.Issued(s_now));
        await using ServiceProvider services = server.Services(store, new StoppedClock(s_now));
        IHostAccessTokens tokens = services.GetRequiredService<IHostAccessTokens>();
        var command = new ProtectedHostTokenStore(ConnectedIndex.Settings, _directory.FullName, TimeProvider.System);
        HostTokens newSignIn = NewSignIn(s_now.AddHours(1));
        using IDisposable hold = await command.LockAsync(cancellationToken);

        // The call reads the earlier sign-in and finds the lock taken before it gives the task back.
        Task<HostAccess?> call = tokens.CurrentAsync(cancellationToken).AsTask();
        await command.WriteAsync(newSignIn);

        // Act
        hold.Dispose();
        Func<Task<HostAccess?>> act = () => call;

        // Assert
        HostUnavailableException failure = (await Assert.That(act).ThrowsExactly<HostUnavailableException>())!;
        await Assert.That((failure.Reason, server.Requests.Count)).IsEqualTo((HostUnavailableReason.SignInChanged, 0));
        await Assert.That(await store.ReadAsync(cancellationToken)).IsEqualTo(newSignIn);
    }

    /// <summary>
    /// Another local Epic of the person renewed the sign-in while this one waited to renew it. That is the same sign-in,
    /// so its token is given, and the refresh token is not spent a second time.
    /// </summary>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C09")]
    public async Task CurrentAsync_AnotherProcessRenewedWhileThisOneWaited_UsesThatSignInAndSpendsNoRefreshToken(CancellationToken cancellationToken)
    {
        // Arrange
        using var server = new TestAuthorizationServer();
        using var store = new MemoryHostTokenStore { Tokens = TestAuthorizationServer.Issued(s_now) };
        store.WhileWaiting = () => store.Tokens = TestAuthorizationServer.Issued(s_now.AddHours(1)) with
        {
            AccessToken = "token-of-the-other-process",
            RefreshToken = "refresh-of-the-other-process"
        };
        await using ServiceProvider services = server.Services(store, new StoppedClock(s_now));
        IHostAccessTokens tokens = services.GetRequiredService<IHostAccessTokens>();

        // Act
        string? token = (await tokens.CurrentAsync(cancellationToken))?.Token;

        // Assert
        await Assert.That((token, server.Requests.Count)).IsEqualTo(("token-of-the-other-process", 0));
    }

    /// <summary>
    /// Two sign-ins that were kept without a name look the same by their name. When the token is another one, nothing
    /// says that it is still the same person, so no token is given.
    /// </summary>
    /// <param name="isRefused">True when the host refused the token, false when it is about to expire.</param>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C11")]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Renewal_SignInWithoutANameReplacedByAnotherWithoutAName_ReportsTheChangeAndSpendsNoRefreshToken(bool isRefused,
        CancellationToken cancellationToken)
    {
        // Arrange
        using var server = new TestAuthorizationServer();
        HostTokens newSignIn = NewSignIn(s_now.AddHours(1)) with { SignIn = null };
        using var store = new MemoryHostTokenStore { Tokens = TestAuthorizationServer.Issued(s_now) with { SignIn = null } };
        store.WhileWaiting = () => store.Tokens = newSignIn;
        await using ServiceProvider services = server.Services(store, new StoppedClock(s_now));
        IHostAccessTokens tokens = services.GetRequiredService<IHostAccessTokens>();

        // Act
        Func<Task<HostAccess?>> act = () => isRefused
            ? tokens.RenewAsync(new(TestAuthorizationServer.AccessToken, null), cancellationToken).AsTask()
            : tokens.CurrentAsync(cancellationToken).AsTask();

        // Assert
        HostUnavailableException failure = (await Assert.That(act).ThrowsExactly<HostUnavailableException>())!;
        await Assert.That((failure.Reason, server.Requests.Count, store.Tokens)).IsEqualTo((HostUnavailableReason.SignInChanged, 0, newSignIn));
    }

    /// <summary>
    /// A sign-in that was kept before sign-ins had a name has none. While its token is the one that the host refused, it
    /// is the same sign-in, so its token is renewed as that of any other.
    /// </summary>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C09")]
    public async Task RenewAsync_SignInKeptWithoutAName_IsRenewedAsTheSameSignIn(CancellationToken cancellationToken)
    {
        // Arrange
        using var server = new TestAuthorizationServer();
        using var store = new MemoryHostTokenStore { Tokens = TestAuthorizationServer.Issued(s_now.AddHours(1)) with { SignIn = null } };
        await using ServiceProvider services = server.Services(store, new StoppedClock(s_now));
        IHostAccessTokens tokens = services.GetRequiredService<IHostAccessTokens>();

        // Act
        HostAccess? access = await tokens.RenewAsync(new(TestAuthorizationServer.AccessToken, null), cancellationToken);

        // Assert
        await Assert.That((access?.Token, access?.SignIn, store.Tokens?.SignIn)).IsEqualTo((TestAuthorizationServer.RenewedAccessToken, null, null));
    }

    // The access that the authorization server issued first, as the host refuses it.
    private static HostAccess Refused() => new(TestAuthorizationServer.AccessToken, TestAuthorizationServer.SignIn);

    // The sign-in that the sign-in command keeps in place of the first one, perhaps that of another person.
    private static HostTokens NewSignIn(DateTimeOffset expiresAt) => TestAuthorizationServer.Issued(expiresAt) with
    {
        AccessToken = "access-token-of-the-new-sign-in",
        RefreshToken = "refresh-token-of-the-new-sign-in",
        SignIn = "sign-in-two"
    };
}
