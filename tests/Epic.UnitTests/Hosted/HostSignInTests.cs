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
        var store = new MemoryHostTokenStore();
        await using ServiceProvider services = server.Services(store, new StoppedClock(s_now));
        HostSignIn signIn = services.GetRequiredService<HostSignIn>();

        // Act
        await signIn.SignInAsync(Path, server.Browser(), s_wait, cancellationToken);

        // Assert
        await Assert.That(store.Tokens).IsEqualTo(new HostTokens("https://epic.test", "client-one", TestAuthorizationServer.AccessToken,
            TestAuthorizationServer.RefreshToken, s_now.AddHours(1), TestAuthorizationServer.TokenAddress));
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
        await using ServiceProvider services = server.Services(new MemoryHostTokenStore());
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
        await using ServiceProvider services = server.Services(new MemoryHostTokenStore());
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
        await using ServiceProvider services = server.Services(new MemoryHostTokenStore());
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
        await using ServiceProvider services = server.Services(new MemoryHostTokenStore());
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
    [Arguments("refused", "refused the sign-in: access_denied: The person [2J said no.")]
    [Arguments("no code", "holds no code")]
    public async Task SignInAsync_AnswerThatIsNotAGrantForThisSignIn_KeepsNothingAndRedeemsNothing(string answer, string reason,
        CancellationToken cancellationToken)
    {
        // Arrange
        using var server = new TestAuthorizationServer { NamesIssuerInAnswer = answer.Contains("issuer", StringComparison.Ordinal) };
        var store = new MemoryHostTokenStore();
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
        await Assert.That(failure.Message).Contains(reason);
        await Assert.That((store.Tokens, server.Requests.Count(request => request.Method == "POST"))).IsEqualTo((null, 0));
    }

    [Test]
    [EpicRequirement("REQ-C10")]
    public async Task SignInAsync_NobodyComesBack_GivesUpAfterTheWaitAndKeepsNothing(CancellationToken cancellationToken)
    {
        // Arrange
        using var server = new TestAuthorizationServer();
        var store = new MemoryHostTokenStore();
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
        var store = new MemoryHostTokenStore { CanProtect = false };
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
    [Arguments(400, """{"error":"invalid_grant","error_description":"The code\u001b[31m expired."}""", "refused the sign-in (status 400): invalid_grant: The code [31m expired.")]
    [Arguments(200, """{"token_type":"Bearer"}""", "gave no token")]
    [Arguments(200, """{"token_type":"mac","access_token":"token-of-another-kind"}""", "gave no token")]
    [Arguments(200, """{"token_type":"Bearer","access_token":"line one\r\nX-Injected: yes"}""", "gave no token")]
    [Arguments(200, "not json", "gave no token")]
    public async Task SignInAsync_TokenEndpointGivesNoUsableBearerToken_KeepsNothingAndSaysWhyInOneLine(int status, string body, string reason,
        CancellationToken cancellationToken)
    {
        // Arrange
        using var server = new TestAuthorizationServer { TokenAnswer = () => TestAuthorizationServer.Json(status, body) };
        var store = new MemoryHostTokenStore();
        await using ServiceProvider services = server.Services(store);
        HostSignIn signIn = services.GetRequiredService<HostSignIn>();

        // Act
        Func<Task> act = () => signIn.SignInAsync(Path, server.Browser(), s_wait, cancellationToken);

        // Assert
        HostSignInException failure = (await Assert.That(act).ThrowsExactly<HostSignInException>())!;
        await Assert.That(failure.Message).Contains(reason).And.DoesNotContain("\n").And.DoesNotContain("\u001b");
        await Assert.That(store.Tokens).IsNull();
    }

    [Test]
    [EpicRequirement("REQ-C09")]
    public async Task SignOut_SignedIn_RemovesTheKeptSignIn()
    {
        // Arrange
        using var server = new TestAuthorizationServer();
        var store = new MemoryHostTokenStore { Tokens = TestAuthorizationServer.Issued(s_now.AddHours(1)) };
        await using ServiceProvider services = server.Services(store);
        HostSignIn signIn = services.GetRequiredService<HostSignIn>();

        // Act
        signIn.SignOut();

        // Assert
        await Assert.That((store.Tokens is null, server.Requests.Count)).IsEqualTo((true, 0));
    }
}
