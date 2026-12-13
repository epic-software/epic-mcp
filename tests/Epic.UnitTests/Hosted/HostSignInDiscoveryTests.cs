using System.Net;
using System.Text;
using Epic.Infra.Hosted.Http;
using Epic.Infra.Hosted.SignIn;
using Epic.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Epic.UnitTests.Hosted;

/// <summary>
/// Checks what local Epic accepts of the sign-in metadata of a host and of its authorization server. Metadata that
/// fails a check ends the sign-in before the person sees a sign-in page.
/// </summary>
public sealed class HostSignInDiscoveryTests
{
    private const string Path = "/api/index/catalog";

    // RFC 8414 puts the metadata of https://login.test/tenant-one here. The test server publishes it at the third place.
    private const string FirstPlace = "https://login.test/.well-known/oauth-authorization-server/tenant-one";
    private static readonly TimeSpan s_wait = TimeSpan.FromSeconds(20);

    [Test]
    [EpicRequirement("REQ-C10")]
    [Arguments("https://login.test/.well-known/oauth-authorization-server/tenant-one")]
    [Arguments("https://login.test/.well-known/openid-configuration/tenant-one")]
    [Arguments("https://login.test/tenant-one/.well-known/openid-configuration")]
    public async Task SignInAsync_AuthorizationServerMetadataAtAStandardPlace_IsFound(string location, CancellationToken cancellationToken)
    {
        // Arrange
        using var server = new TestAuthorizationServer { MetadataLocation = location };
        using var store = new MemoryHostTokenStore();
        await using ServiceProvider services = server.Services(store);
        HostSignIn signIn = services.GetRequiredService<HostSignIn>();

        // Act
        await signIn.SignInAsync(Path, server.Browser(), s_wait, cancellationToken);

        // Assert
        await Assert.That(store.Tokens?.AccessToken).IsEqualTo(TestAuthorizationServer.AccessToken);
    }

    /// <summary>
    /// An authorization server can answer at a place where it publishes nothing with a redirect to a page, or with the
    /// page itself. That is no metadata there, as a 404 is, so the next place is asked.
    /// </summary>
    /// <param name="answer">What the first place answers with.</param>
    /// <param name="cancellationToken">Cancels the sign-in when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C10")]
    [Arguments("a redirect")]
    [Arguments("a large page")]
    public async Task SignInAsync_FirstPlaceOfTheMetadataAnswersWithSomethingElse_AsksTheNextPlace(string answer, CancellationToken cancellationToken)
    {
        // Arrange
        using var server = new TestAuthorizationServer();
        server.Instead[FirstPlace] = () => Elsewhere(answer);
        using var store = new MemoryHostTokenStore();
        await using ServiceProvider services = server.Services(store);
        HostSignIn signIn = services.GetRequiredService<HostSignIn>();

        // Act
        await signIn.SignInAsync(Path, server.Browser(), s_wait, cancellationToken);

        // Assert
        await Assert.That(store.Tokens?.AccessToken).IsEqualTo(TestAuthorizationServer.AccessToken);
        await Assert.That(server.Requests.Select(static request => request.Address)).Contains(FirstPlace);
    }

    /// <summary>
    /// When no place has metadata, the person is told which server publishes none. It is not the host.
    /// </summary>
    /// <param name="answer">What every place answers with.</param>
    /// <param name="cancellationToken">Cancels the sign-in when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C10")]
    [Arguments("a redirect")]
    [Arguments("a large page")]
    public async Task SignInAsync_EveryPlaceOfTheMetadataAnswersWithSomethingElse_NamesTheAuthorizationServer(string answer,
        CancellationToken cancellationToken)
    {
        // Arrange
        using var server = new TestAuthorizationServer();
        foreach (string place in new[] { FirstPlace, "https://login.test/.well-known/openid-configuration/tenant-one", server.MetadataLocation })
        {
            server.Instead[place] = () => Elsewhere(answer);
        }

        using var store = new MemoryHostTokenStore();
        await using ServiceProvider services = server.Services(store);
        HostSignIn signIn = services.GetRequiredService<HostSignIn>();

        // Act
        Func<Task> act = () => signIn.SignInAsync(Path, server.Browser(), s_wait, cancellationToken);

        // Assert
        HostSignInException failure = (await Assert.That(act).ThrowsExactly<HostSignInException>())!;
        await Assert.That(failure.Message).IsEqualTo("The authorization server https://login.test publishes no metadata that local Epic can read.");
    }

    /// <summary>
    /// The person signs in at another server than the host. When that server cannot be reached, the message names it, so
    /// nobody looks for the cause at the host.
    /// </summary>
    /// <param name="address">The address that cannot be reached.</param>
    /// <param name="message">What the person reads.</param>
    /// <param name="cancellationToken">Cancels the sign-in when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C10")]
    [Arguments("https://epic.test/api/index/catalog", "No connection to https://epic.test could be made.")]
    [Arguments(FirstPlace, "No connection to https://login.test could be made.")]
    [Arguments("https://login.test/tenant-one/oauth2/token", "No connection to https://login.test could be made.")]
    public async Task SignInAsync_ServerThatCannotBeReached_IsNamedInTheMessage(string address, string message, CancellationToken cancellationToken)
    {
        // Arrange
        using var server = new TestAuthorizationServer();
        server.Instead[address] = static () => throw new HttpRequestException(HttpRequestError.ConnectionError, "refused");
        using var store = new MemoryHostTokenStore();
        await using ServiceProvider services = server.Services(store);
        HostSignIn signIn = services.GetRequiredService<HostSignIn>();

        // Act
        Func<Task> act = () => signIn.SignInAsync(Path, server.Browser(), s_wait, cancellationToken);

        // Assert
        HostUnavailableException failure = (await Assert.That(act).ThrowsExactly<HostUnavailableException>())!;
        await Assert.That((failure.Message, failure.Reason)).IsEqualTo((message, HostUnavailableReason.NoConnection));
        await Assert.That(failure.InnerException).IsTypeOf<HttpRequestException>();
    }

    /// <summary>
    /// A host may say more in its challenge than where its metadata is, as it does for a token without the scope.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-C10")]
    [Arguments("error=\"invalid_token\", ")]
    [Arguments("realm=\"epic\", error=\"insufficient_scope\", scope=\"api://epic/access\", ")]
    public async Task SignInAsync_ChallengeWithOtherParameters_StillFindsTheMetadata(string before, CancellationToken cancellationToken)
    {
        // Arrange
        using var server = new TestAuthorizationServer { ChallengeStart = before };
        using var store = new MemoryHostTokenStore();
        await using ServiceProvider services = server.Services(store);
        HostSignIn signIn = services.GetRequiredService<HostSignIn>();

        // Act
        await signIn.SignInAsync(Path, server.Browser(), s_wait, cancellationToken);

        // Assert
        await Assert.That(store.Tokens?.AccessToken).IsEqualTo(TestAuthorizationServer.AccessToken);
    }

    [Test]
    [EpicRequirement("REQ-C10")]
    public async Task SignInAsync_AuthorizationServerListsNoProofKeyMethods_SignsInWithS256(CancellationToken cancellationToken)
    {
        // Arrange
        using var server = new TestAuthorizationServer { ProofKeyMethods = null };
        using var store = new MemoryHostTokenStore();
        await using ServiceProvider services = server.Services(store);
        HostSignIn signIn = services.GetRequiredService<HostSignIn>();

        // Act
        await signIn.SignInAsync(Path, server.Browser(), s_wait, cancellationToken);

        // Assert
        await Assert.That(server.Authorization!["code_challenge_method"]).IsEqualTo("S256");
    }

    [Test]
    [EpicRequirement("REQ-C10")]
    [Arguments("metadata on another origin", "names sign-in metadata at another address")]
    [Arguments("metadata without TLS", "names sign-in metadata at another address")]
    [Arguments("no challenge", "did not say how to sign in")]
    [Arguments("resource on another origin", "describes another address than the host")]
    [Arguments("resource on another port", "describes another address than the host")]
    [Arguments("no authorization server", "names no authorization server")]
    [Arguments("authorization server without TLS", "whose address local Epic does not accept")]
    [Arguments("another issuer", "states another issuer")]
    [Arguments("issuer that differs in a slash", "states another issuer")]
    [Arguments("no S256", "does not support the proof key")]
    [Arguments("sign-in page without TLS", "states no usable 'authorization_endpoint'")]
    [Arguments("token endpoint without TLS", "states no usable 'token_endpoint'")]
    [Arguments("scope with a space", "names a scope that cannot be requested")]
    [Arguments("no metadata of the authorization server", "publishes no metadata")]
    public async Task SignInAsync_MetadataThatFailsACheck_EndsTheSignInBeforeASignInPageOpens(string fault, string reason,
        CancellationToken cancellationToken)
    {
        // Arrange
        using var server = new TestAuthorizationServer();
        switch (fault)
        {
            case "metadata on another origin": server.MetadataChallenge = "https://other.test/.well-known/oauth-protected-resource"; break;
            case "metadata without TLS": server.MetadataChallenge = "http://epic.test/.well-known/oauth-protected-resource"; break;
            case "no challenge": server.MetadataChallenge = null; break;
            case "resource on another origin": server.Resource = "https://other.test/mcp"; break;
            case "resource on another port": server.Resource = "https://epic.test:8443/mcp"; break;
            case "no authorization server": server.AuthorizationServers = []; break;
            case "authorization server without TLS": server.AuthorizationServers = ["http://login.test/tenant-one"]; break;
            case "another issuer": server.StatedIssuer = "https://login.test/tenant-two"; break;
            case "issuer that differs in a slash": server.StatedIssuer = TestAuthorizationServer.Issuer + "/"; break;
            case "no S256": server.ProofKeyMethods = ["plain"]; break;
            case "sign-in page without TLS": server.StatedAuthorizationEndpoint = "http://login.test/tenant-one/oauth2/authorize"; break;
            case "token endpoint without TLS": server.StatedTokenEndpoint = "http://login.test/tenant-one/oauth2/token"; break;
            case "scope with a space": server.Scopes = ["api://epic/access offline_access"]; break;
            default: server.MetadataLocation = "https://login.test/nowhere"; break;
        }

        using var store = new MemoryHostTokenStore();
        await using ServiceProvider services = server.Services(store);
        HostSignIn signIn = services.GetRequiredService<HostSignIn>();
        int opened = 0;

        // Act
        Func<Task> act = () => signIn.SignInAsync(Path, _ => opened++, s_wait, cancellationToken);

        // Assert
        HostSignInException failure = (await Assert.That(act).ThrowsExactly<HostSignInException>())!;
        await Assert.That(failure.Message).Contains(reason);
        await Assert.That((opened, store.Tokens, server.Requests.Count(request => !request.Address.StartsWith("https://epic.test/", StringComparison.Ordinal)
                && !request.Address.StartsWith("https://login.test/", StringComparison.Ordinal))))
            .IsEqualTo((0, null, 0));
    }

    // An answer that is no metadata: the way to a page of the server, or a page above the size that a sign-in reads.
    private static HttpResponseMessage Elsewhere(string answer)
    {
        if (answer == "a large page")
        {
            return new(HttpStatusCode.OK) { Content = new StringContent(new string('x', (256 * 1024) + 1), Encoding.UTF8, "text/html") };
        }

        var redirect = new HttpResponseMessage(HttpStatusCode.Redirect);
        redirect.Headers.Location = new("https://login.test/start");
        return redirect;
    }
}
