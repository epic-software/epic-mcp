using Epic.Infra.Hosted.Http;
using Epic.Infra.Hosted.SignIn;
using Epic.Infra.Hosted.SignIn.Cache;
using Epic.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Epic.UnitTests.Hosted;

/// <summary>
/// Signs a person in against a test host and a test authorization server: what is asked of the sign-in page, what is
/// redeemed, what is kept, and which answers are refused without keeping anything.
/// </summary>
public sealed class HostSignInTests
{
    private const string Path = "/api/index/catalog";
    private static readonly DateTimeOffset s_now = new(2026, 12, 12, 9, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan s_wait = TimeSpan.FromSeconds(20);

    [Test]
    [EpicRequirement("REQ-C10")]
    public async Task SignInAsync_PersonSignsIn_KeepsTheTokensForThisHostAndClient(CancellationToken cancellationToken)
    {
        // Arrange
        using var server = new TestAuthorizationServer();
        using var store = new MemoryHostTokenStore();
        await using ServiceProvider services = server.Services(store, new StoppedClock(s_now));
        HostSignIn signIn = services.GetRequiredService<HostSignIn>();

        // Act
        await signIn.SignInAsync(Path, server.Browser(), s_wait, cancellationToken);

        // Assert
        await Assert.That(store.Tokens).IsEqualTo(new HostTokens("https://epic.test", "client-one", TestAuthorizationServer.AccessToken,
            TestAuthorizationServer.RefreshToken, s_now.AddHours(1), TestAuthorizationServer.TokenAddress, store.Tokens?.SignIn));
    }

    /// <summary>
    /// Every sign-in gets a name of its own, also when the same person signs in twice. The name is how a running local
    /// Epic tells a new sign-in from a renewal of the one it used.
    /// </summary>
    /// <param name="cancellationToken">Cancels the sign-ins when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C11")]
    public async Task SignInAsync_PersonSignsInTwice_GivesEachSignInANameOfItsOwn(CancellationToken cancellationToken)
    {
        // Arrange
        using var server = new TestAuthorizationServer();
        using var store = new MemoryHostTokenStore();
        await using ServiceProvider services = server.Services(store, new StoppedClock(s_now));
        HostSignIn signIn = services.GetRequiredService<HostSignIn>();
        await signIn.SignInAsync(Path, server.Browser(), s_wait, cancellationToken);
        string? first = store.Tokens?.SignIn;

        // Act
        await signIn.SignInAsync(Path, server.Browser(), s_wait, cancellationToken);

        // Assert
        string? second = store.Tokens?.SignIn;
        await Assert.That((string.IsNullOrEmpty(first), string.IsNullOrEmpty(second), first == second)).IsEqualTo((false, false, false));
    }

    /// <summary>
    /// A sign-in can be renewed without the person only when it was asked for. The authorization server says whether it
    /// offers that; the host need not, and local Epic never asks for it alone or twice.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-C10")]
    [Arguments("api://epic/access", "openid offline_access", "api://epic/access offline_access")]
    [Arguments("api://epic/access api://epic/read", "offline_access", "api://epic/access api://epic/read offline_access")]
    [Arguments("api://epic/access", "openid profile", "api://epic/access")]
    [Arguments("api://epic/access", "OFFLINE_ACCESS", "api://epic/access")]
    [Arguments("api://epic/access", "", "api://epic/access")]
    [Arguments("api://epic/access", null, "api://epic/access")]
    [Arguments("api://epic/access offline_access", "offline_access", "api://epic/access offline_access")]
    [Arguments("offline_access api://epic/access", null, "offline_access api://epic/access")]
    [Arguments("", "offline_access", null)]
    public async Task SignInAsync_ScopesOfTheHostAndOfTheAuthorizationServer_AsksForRenewalOnlyWhenTheServerOffersIt(string named,
        string? offered, string? expected, CancellationToken cancellationToken)
    {
        // Arrange
        using var server = new TestAuthorizationServer
        {
            Scopes = named.Split(' ', StringSplitOptions.RemoveEmptyEntries),
            OfferedScopes = offered?.Split(' ', StringSplitOptions.RemoveEmptyEntries)
        };
        using var store = new MemoryHostTokenStore();
        await using ServiceProvider services = server.Services(store);
        HostSignIn signIn = services.GetRequiredService<HostSignIn>();

        // Act
        await signIn.SignInAsync(Path, server.Browser(), s_wait, cancellationToken);

        // Assert
        await Assert.That(server.Authorization!.GetValueOrDefault("scope")).IsEqualTo(expected);
    }

    [Test]
    [EpicRequirement("REQ-C10")]
    public async Task SignInAsync_PersonSignsIn_AsksTheSignInPageForACodeWithAProofKeyAndALoopbackRedirect(CancellationToken cancellationToken)
    {
        // Arrange
        using var server = new TestAuthorizationServer();
        using var store = new MemoryHostTokenStore();
        await using ServiceProvider services = server.Services(store);
        HostSignIn signIn = services.GetRequiredService<HostSignIn>();

        // Act
        await signIn.SignInAsync(Path, server.Browser(), s_wait, cancellationToken);

        // Assert
        IReadOnlyDictionary<string, string> asked = server.Authorization!;
        var redirect = new Uri(asked["redirect_uri"]);
        await Assert.That(asked.Keys.Order()).IsEquivalentTo(
            ["client_id", "code_challenge", "code_challenge_method", "redirect_uri", "response_type", "scope", "state"]);
        await Assert.That((asked["response_type"], asked["client_id"], asked["code_challenge_method"], asked["scope"]))
            .IsEqualTo(("code", "client-one", "S256", "api://epic/access offline_access"));
        await Assert.That((redirect.Scheme, redirect.Host, redirect.AbsolutePath, asked["state"].Length, asked["code_challenge"].Length))
            .IsEqualTo(("http", "127.0.0.1", "/callback", 43, 43));
    }

    [Test]
    [EpicRequirement("REQ-C10")]
    public async Task SignInAsync_PersonSignsIn_RedeemsTheCodeOnceAtTheTokenEndpointWithoutAToken(CancellationToken cancellationToken)
    {
        // Arrange
        using var server = new TestAuthorizationServer();
        using var store = new MemoryHostTokenStore();
        await using ServiceProvider services = server.Services(store);
        HostSignIn signIn = services.GetRequiredService<HostSignIn>();

        // Act
        await signIn.SignInAsync(Path, server.Browser(), s_wait, cancellationToken);

        // Assert
        SignInRequest redeemed = server.Requests.Single(request => request.Method == "POST");
        await Assert.That((redeemed.Address, redeemed.Token, redeemed.Form["grant_type"], redeemed.Form["code"], redeemed.Form["client_id"],
                redeemed.Form["redirect_uri"]))
            .IsEqualTo((TestAuthorizationServer.TokenAddress.AbsoluteUri, null, "authorization_code", TestAuthorizationServer.Code, "client-one",
                server.Authorization!["redirect_uri"]));
        await Assert.That(server.Requests.Select(request => request.Token ?? "").Distinct()).IsEquivalentTo([""]);
    }

    [Test]
    [EpicRequirement("REQ-C10")]
    public async Task SignInAsync_BrowserComesBack_ShowsAFixedPageThatRepeatsNothingOfTheAnswer(CancellationToken cancellationToken)
    {
        // Arrange
        using var server = new TestAuthorizationServer();
        using var store = new MemoryHostTokenStore();
        await using ServiceProvider services = server.Services(store);
        HostSignIn signIn = services.GetRequiredService<HostSignIn>();

        // Act
        await signIn.SignInAsync(Path, server.Browser(answer => answer["note"] = "<script>alert(1)</script>"), s_wait, cancellationToken);

        // Assert
        string page = await server.PageShown;
        await Assert.That(page).Contains("You can close this window").And.DoesNotContain("script").And.DoesNotContain(TestAuthorizationServer.Code);
    }

    [Test]
    [EpicRequirement("REQ-C10")]
    [Arguments("another state", "does not belong to this sign-in")]
    [Arguments("no state", "does not belong to this sign-in")]
    [Arguments("another issuer", "does not come from the authorization server")]
    [Arguments("no issuer where one is promised", "does not come from the authorization server")]
    [Arguments("refused", "refused the sign-in: access was denied")]
    [Arguments("no code", "holds no code")]
    public async Task SignInAsync_AnswerThatIsNotAGrantForThisSignIn_KeepsNothingAndRedeemsNothing(string answer, string reason,
        CancellationToken cancellationToken)
    {
        // Arrange
        using var server = new TestAuthorizationServer { NamesIssuerInAnswer = answer.Contains("issuer", StringComparison.Ordinal) };
        using var store = new MemoryHostTokenStore();
        await using ServiceProvider services = server.Services(store);
        HostSignIn signIn = services.GetRequiredService<HostSignIn>();
        Action<Uri> browser = server.Browser(parameters =>
        {
            switch (answer)
            {
                case "another state": parameters["state"] = "state-of-somebody-else"; break;
                case "no state": parameters.Remove("state"); break;
                case "another issuer": parameters["iss"] = "https://login.other.test"; break;
                case "no issuer where one is promised": parameters.Remove("iss"); break;
                case "refused": parameters.Remove("code"); parameters["error"] = "access_denied"; parameters["error_description"] = "The person\u001b[2J said\r\nno."; break;
                default: parameters.Remove("code"); break;
            }
        });

        // Act
        Func<Task> act = () => signIn.SignInAsync(Path, browser, s_wait, cancellationToken);

        // Assert
        HostSignInException failure = (await Assert.That(act).ThrowsExactly<HostSignInException>())!;
        await Assert.That(failure.Message).Contains(reason).And.DoesNotContain("said");
        await Assert.That((store.Tokens, server.Requests.Count(request => request.Method == "POST"))).IsEqualTo((null, 0));
    }

    [Test]
    [EpicRequirement("REQ-C10")]
    public async Task SignInAsync_NobodyComesBack_GivesUpAfterTheWaitAndKeepsNothing(CancellationToken cancellationToken)
    {
        // Arrange
        using var server = new TestAuthorizationServer();
        using var store = new MemoryHostTokenStore();
        await using ServiceProvider services = server.Services(store);
        HostSignIn signIn = services.GetRequiredService<HostSignIn>();

        // Act
        Func<Task> act = () => signIn.SignInAsync(Path, _ => { }, TimeSpan.FromMilliseconds(200), cancellationToken);

        // Assert
        HostSignInException failure = (await Assert.That(act).ThrowsExactly<HostSignInException>())!;
        await Assert.That((failure.Message.Contains("in time", StringComparison.Ordinal), store.Tokens)).IsEqualTo((true, null));
    }

    [Test]
    [EpicRequirement("REQ-C09")]
    public async Task SignInAsync_SignInCannotBeProtectedOnThisPc_RefusesBeforeAnythingIsSentOrOpened(CancellationToken cancellationToken)
    {
        // Arrange
        using var server = new TestAuthorizationServer();
        using var store = new MemoryHostTokenStore { CanProtect = false };
        await using ServiceProvider services = server.Services(store);
        HostSignIn signIn = services.GetRequiredService<HostSignIn>();
        int opened = 0;

        // Act
        Func<Task> act = () => signIn.SignInAsync(Path, _ => opened++, s_wait, cancellationToken);

        // Assert
        await Assert.That(act).ThrowsExactly<HostSignInException>();
        await Assert.That((server.Requests.Count, opened, store.Tokens)).IsEqualTo((0, 0, null));
    }

    [Test]
    [EpicRequirement("REQ-C10")]
    [Arguments(400, """{"error":"invalid_grant","error_description":"The code\u001b[31m expired."}""", "refused the sign-in (status 400): the code of this sign-in is not valid")]
    [Arguments(400, "{}", "refused the sign-in (status 400): it gave no reason.")]
    [Arguments(403, "<html>blocked</html>", "refused the sign-in (status 403): it gave no reason.")]
    [Arguments(200, """{"token_type":"Bearer"}""", "gave no token")]
    [Arguments(200, """{"token_type":"mac","access_token":"token-of-another-kind"}""", "gave no token")]
    [Arguments(200, """{"token_type":"Bearer","access_token":"line one\r\nX-Injected: yes"}""", "gave no token")]
    [Arguments(200, "not json", "gave no token")]
    public async Task SignInAsync_TokenEndpointGivesNoUsableBearerToken_KeepsNothingAndSaysWhyInOneLine(int status, string body, string reason,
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
        await Assert.That(failure.Message).Contains(reason).And.DoesNotContain("\n").And.DoesNotContain("\u001b").And.DoesNotContain("expired");
        await Assert.That(store.Tokens).IsNull();
    }

    /// <summary>
    /// A person who is signed in starts a new sign-in, perhaps as somebody else, and it ends before it is complete. The
    /// sign-in kept before stays as it was, wherever the new one ended.
    /// </summary>
    /// <param name="end">Where the new sign-in ends.</param>
    /// <param name="cancellationToken">Cancels the sign-in when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C25")]
    [Arguments("the host does not say how to sign in")]
    [Arguments("nobody comes back from the sign-in page")]
    [Arguments("the sign-in page refuses")]
    [Arguments("the token endpoint refuses the code")]
    [Arguments("the token endpoint gives no token")]
    [Arguments("the new sign-in cannot be written")]
    public async Task SignInAsync_EndsBeforeItIsComplete_KeepsTheEarlierSignIn(string end, CancellationToken cancellationToken)
    {
        // Arrange
        using var server = new TestAuthorizationServer();
        HostTokens earlier = TestAuthorizationServer.Issued(s_now.AddHours(1)) with
        {
            AccessToken = "earlier-access",
            RefreshToken = "earlier-refresh"
        };
        using var store = new MemoryHostTokenStore { Tokens = earlier };
        Action<Uri> browser = server.Browser();
        TimeSpan wait = s_wait;
        switch (end)
        {
            case "the host does not say how to sign in": server.MetadataChallenge = null; break;
            case "nobody comes back from the sign-in page": browser = _ => { }; wait = TimeSpan.FromMilliseconds(200); break;
            case "the sign-in page refuses": browser = server.Browser(answer => answer["error"] = "access_denied"); break;
            case "the token endpoint refuses the code": server.TokenAnswer = () => TestAuthorizationServer.Json(400, """{"error":"invalid_grant"}"""); break;
            case "the token endpoint gives no token": server.TokenAnswer = () => TestAuthorizationServer.Json(200, "{}"); break;
            default: store.Failure = new HostUnavailableException(HostUnavailableReason.KeptSignInUnavailable); break;
        }

        await using ServiceProvider services = server.Services(store, new StoppedClock(s_now));
        HostSignIn signIn = services.GetRequiredService<HostSignIn>();

        // Act
        Func<Task> act = () => signIn.SignInAsync(Path, browser, wait, cancellationToken);

        // Assert
        await Assert.That(act).ThrowsExactly<HostSignInException>();
        await Assert.That(store.Tokens).IsEqualTo(earlier);
    }

    [Test]
    [EpicRequirement("REQ-C09")]
    public async Task SignOutAsync_SignedIn_RemovesTheKeptSignIn(CancellationToken cancellationToken)
    {
        // Arrange
        using var server = new TestAuthorizationServer();
        using var store = new MemoryHostTokenStore { Tokens = TestAuthorizationServer.Issued(s_now.AddHours(1)) };
        await using ServiceProvider services = server.Services(store);
        HostSignIn signIn = services.GetRequiredService<HostSignIn>();

        // Act
        await signIn.SignOutAsync(cancellationToken);

        // Assert
        await Assert.That((store.Tokens is null, server.Requests.Count)).IsEqualTo((true, 0));
    }

    /// <summary>
    /// A running local Epic renews the sign-in while the person signs out. The sign-out waits for the renewal, so the
    /// renewal cannot write back the sign-in that the sign-out removed.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-C25")]
    public async Task SignOutAsync_RenewalInProgress_WaitsForItAndKeepsNoSignIn(CancellationToken cancellationToken)
    {
        // Arrange
        using var store = new MemoryHostTokenStore { Tokens = TestAuthorizationServer.Issued(s_now) };
        using var running = new TestAuthorizationServer();
        await using ServiceProvider runningServices = running.Services(store, new StoppedClock(s_now));
        TaskCompletionSource release = Signal();
        (Task<HostAccess?> renewal, Task held) = HoldRenewal(running, runningServices, release, cancellationToken);
        await held.WaitAsync(s_wait, cancellationToken);
        using var command = new TestAuthorizationServer();
        await using ServiceProvider commandServices = command.Services(store);
        TaskCompletionSource asked = Signal();
        store.LockRequested = () => asked.TrySetResult();
        Task signOut = commandServices.GetRequiredService<HostSignIn>().SignOutAsync(cancellationToken);
        await Task.WhenAny(asked.Task, signOut).WaitAsync(s_wait, cancellationToken);
        bool waited = !signOut.IsCompleted;

        // Act
        release.TrySetResult();
        await Task.WhenAll(renewal, signOut).WaitAsync(s_wait, cancellationToken);

        // Assert
        await Assert.That((waited, store.Tokens is null)).IsEqualTo((true, true));
    }

    /// <summary>
    /// A running local Epic renews the sign-in of one account while the person signs in as another. The sign-in waits
    /// for the renewal, whether the renewal is granted or refused, so the new sign-in is the one that stays.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-C25")]
    [Arguments(200, """{"token_type":"Bearer","access_token":"old-account-access","expires_in":3600,"refresh_token":"old-account-refresh"}""")]
    [Arguments(400, """{"error":"invalid_grant"}""")]
    public async Task SignInAsync_RenewalOfAnotherAccountInProgress_WaitsForItAndKeepsTheNewSignIn(int renewalStatus, string renewalAnswer,
        CancellationToken cancellationToken)
    {
        // Arrange
        using var store = new MemoryHostTokenStore { Tokens = TestAuthorizationServer.Issued(s_now) };
        using var oldAccount = new TestAuthorizationServer { TokenAnswer = () => TestAuthorizationServer.Json(renewalStatus, renewalAnswer) };
        await using ServiceProvider runningServices = oldAccount.Services(store, new StoppedClock(s_now));
        TaskCompletionSource release = Signal();
        (Task<HostAccess?> renewal, Task held) = HoldRenewal(oldAccount, runningServices, release, cancellationToken);
        await held.WaitAsync(s_wait, cancellationToken);
        using var newAccount = new TestAuthorizationServer
        {
            TokenAnswer = () => TestAuthorizationServer.Json(200, TestAuthorizationServer.Grant("new-account-access", "new-account-refresh"))
        };
        await using ServiceProvider commandServices = newAccount.Services(store, new StoppedClock(s_now));
        TaskCompletionSource asked = Signal();
        store.LockRequested = () => asked.TrySetResult();
        Task signIn = commandServices.GetRequiredService<HostSignIn>().SignInAsync(Path, newAccount.Browser(), s_wait, cancellationToken);
        await Task.WhenAny(asked.Task, signIn).WaitAsync(s_wait, cancellationToken);
        bool waited = !signIn.IsCompleted;

        // Act
        release.TrySetResult();
        await Task.WhenAll(renewal, signIn).WaitAsync(s_wait, cancellationToken);

        // Assert
        await Assert.That((waited, store.Tokens?.AccessToken, store.Tokens?.RefreshToken)).IsEqualTo((true, "new-account-access", "new-account-refresh"));
    }

    [Test]
    [EpicRequirement("REQ-C25")]
    public async Task SignOutAsync_StoppedWhileARenewalIsInProgress_KeepsTheSignIn(CancellationToken cancellationToken)
    {
        // Arrange
        HostTokens kept = TestAuthorizationServer.Issued(s_now.AddHours(1));
        using var store = new MemoryHostTokenStore { Tokens = kept };
        using IDisposable renewal = await store.LockAsync(cancellationToken);
        using var server = new TestAuthorizationServer();
        await using ServiceProvider services = server.Services(store);
        TaskCompletionSource asked = Signal();
        store.LockRequested = () => asked.TrySetResult();
        using var stop = new CancellationTokenSource();
        Task signOut = services.GetRequiredService<HostSignIn>().SignOutAsync(stop.Token);
        await asked.Task.WaitAsync(s_wait, cancellationToken);

        // Act
        await stop.CancelAsync();

        // Assert
        await Assert.That(() => signOut.WaitAsync(s_wait, cancellationToken)).Throws<OperationCanceledException>();
        await Assert.That(store.Tokens).IsEqualTo(kept);
    }

    /// <summary>
    /// The person stops the sign-in after the code was redeemed, while it waits for a renewal to finish. What was kept
    /// before stays.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-C25")]
    public async Task SignInAsync_StoppedWhileARenewalIsInProgress_KeepsTheFormerSignIn(CancellationToken cancellationToken)
    {
        // Arrange
        HostTokens kept = TestAuthorizationServer.Issued(s_now.AddHours(1)) with { AccessToken = "former-access" };
        using var store = new MemoryHostTokenStore { Tokens = kept };
        using IDisposable renewal = await store.LockAsync(cancellationToken);
        using var server = new TestAuthorizationServer();
        await using ServiceProvider services = server.Services(store);
        TaskCompletionSource asked = Signal();
        store.LockRequested = () => asked.TrySetResult();
        using var stop = new CancellationTokenSource();
        Task signIn = services.GetRequiredService<HostSignIn>().SignInAsync(Path, server.Browser(), s_wait, stop.Token);
        await asked.Task.WaitAsync(s_wait, cancellationToken);

        // Act
        await stop.CancelAsync();

        // Assert
        await Assert.That(() => signIn.WaitAsync(s_wait, cancellationToken)).Throws<OperationCanceledException>();
        await Assert.That((store.Tokens, server.Requests.Count(request => request.Form.GetValueOrDefault("grant_type") == "authorization_code")))
            .IsEqualTo((kept, 1));
    }

    // Starts a renewal in a running local Epic and holds it inside the token endpoint, with the lock taken, until the
    // test releases it. Held completes once the renewal is inside the token endpoint; Renewal once it has finished.
    private static (Task<HostAccess?> Renewal, Task Held) HoldRenewal(TestAuthorizationServer server, ServiceProvider services,
        TaskCompletionSource release, CancellationToken cancellationToken)
    {
        TaskCompletionSource entered = Signal();
        server.BeforeTokenAnswer = async stop =>
        {
            entered.TrySetResult();
            await release.Task.WaitAsync(stop);
        };
        return (services.GetRequiredService<IHostAccessTokens>().CurrentAsync(cancellationToken).AsTask(), entered.Task);
    }

    private static TaskCompletionSource Signal() => new(TaskCreationOptions.RunContinuationsAsynchronously);
}
