using System.Buffers.Text;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using Epic.Infra.Hosted.Http;
using Epic.Infra.Hosted.SignIn.Cache;
using Microsoft.Extensions.DependencyInjection;

namespace Epic.Testing;

/// <summary>
/// Plays everything that a sign-in talks to, without a network: the host with its sign-in metadata, the authorization
/// server with its metadata and token endpoint, and the person with their browser.
/// </summary>
/// <remarks>
/// It behaves like a correct host and a correct authorization server until a test changes one of its settings. The
/// token endpoint checks the proof key as RFC 7636 asks, so a sign-in that sends a wrong verifier is refused here too.
/// </remarks>
internal sealed class TestAuthorizationServer : HttpMessageHandler
{
    internal const string Issuer = "https://login.test/tenant-one";
    internal const string AccessToken = "issued-access-token-one";
    internal const string RefreshToken = "issued-refresh-token-one";
    internal const string RenewedAccessToken = "issued-access-token-two";
    internal const string RenewedRefreshToken = "issued-refresh-token-two";
    internal const string Code = "issued-code-one";
    internal const string SignIn = "sign-in-one";
    internal const string CatalogAddress = "https://epic.test/api/index/catalog";
    internal static readonly Uri TokenAddress = new("https://login.test/tenant-one/oauth2/token");
    private string _validAccessToken = AccessToken;
    private string _validRefreshToken = RefreshToken;

    /// <summary>
    /// Gets or sets what the host names as the address of its sign-in metadata. <see langword="null"/>: it names none.
    /// </summary>
    internal string? MetadataChallenge { get; set; } = "https://epic.test/.well-known/oauth-protected-resource/mcp";

    /// <summary>
    /// Gets or sets other parameters of the challenge, written before the address of the metadata.
    /// </summary>
    internal string ChallengeStart { get; set; } = "";

    internal string Resource { get; set; } = "https://epic.test/mcp";

    internal string[] AuthorizationServers { get; set; } = [Issuer];

    internal string[] Scopes { get; set; } = ["api://epic/access"];

    /// <summary>
    /// Gets or sets the scopes that the authorization server says it supports, or null when it does not say.
    /// </summary>
    internal string[]? OfferedScopes { get; set; } = ["openid", "profile", "offline_access"];

    /// <summary>
    /// Gets or sets where the authorization server publishes its metadata. The default is the place of OpenID Connect Discovery.
    /// </summary>
    internal string MetadataLocation { get; set; } = Issuer + "/.well-known/openid-configuration";

    internal string StatedIssuer { get; set; } = Issuer;

    internal string StatedAuthorizationEndpoint { get; set; } = "https://login.test/tenant-one/oauth2/authorize";

    internal string StatedTokenEndpoint { get; set; } = TokenAddress.AbsoluteUri;

    /// <summary>
    /// Gets or sets the proof key methods that the authorization server lists. <see langword="null"/>: it lists none.
    /// </summary>
    internal string[]? ProofKeyMethods { get; set; } = ["S256"];

    internal bool NamesIssuerInAnswer { get; set; }

    /// <summary>
    /// Gets or sets an answer of the token endpoint that replaces the correct one.
    /// </summary>
    internal Func<HttpResponseMessage>? TokenAnswer { get; set; }

    /// <summary>
    /// Gets or sets what the token endpoint waits for before it answers, to hold a renewal or a redemption in flight.
    /// </summary>
    internal Func<CancellationToken, Task>? BeforeTokenAnswer { get; set; }

    /// <summary>
    /// Gets answers that replace the correct ones, by the address that is asked. One that throws plays a server that
    /// cannot be reached.
    /// </summary>
    internal Dictionary<string, Func<HttpResponseMessage>> Instead { get; } = new(StringComparer.Ordinal);

    internal List<SignInRequest> Requests { get; } = [];

    /// <summary>
    /// Gets the parameters that the sign-in page received, once the browser was opened.
    /// </summary>
    internal IReadOnlyDictionary<string, string>? Authorization { get; private set; }

    /// <summary>
    /// Gets the page that the browser was shown when it came back to this PC.
    /// </summary>
    internal Task<string> PageShown { get; private set; } = Task.FromResult("");

    /// <summary>
    /// Builds the services of connected mode with this as the only thing the network holds.
    /// </summary>
    internal ServiceProvider Services(IHostTokenStore store, TimeProvider? clock = null)
    {
        var services = new ServiceCollection();
        services.AddSingleton(new HostTransport(this, TimeSpan.FromSeconds(30)));
        services.AddSingleton(store);
        if (clock is not null)
        {
            services.AddSingleton(clock);
        }

        services.AddHostConnection(ConnectedIndex.Settings);
        return services.BuildServiceProvider();
    }

    /// <summary>
    /// Gives the person and their browser: they follow the address of the sign-in page, sign in, and come back to the
    /// loopback address with the answer.
    /// </summary>
    /// <param name="change">Changes the answer, to play an answer that does not belong to the sign-in.</param>
    internal Action<Uri> Browser(Action<Dictionary<string, string>>? change = null) => page =>
    {
        Authorization = Parameters(page.Query.TrimStart('?'));
        var answer = new Dictionary<string, string> { ["code"] = Code, ["state"] = Authorization.GetValueOrDefault("state", "") };
        if (NamesIssuerInAnswer)
        {
            answer["iss"] = Issuer;
        }

        change?.Invoke(answer);
        string back = Authorization["redirect_uri"] + "?" + string.Join('&', answer.Select(pair => $"{pair.Key}={Uri.EscapeDataString(pair.Value)}"));
        PageShown = Task.Run(async () =>
        {
            using var browser = new HttpClient();
            return await browser.GetStringAsync(back);
        });
    };

    /// <summary>
    /// Gives the sign-in that the authorization server issued first, as a store would hold it. It carries the name
    /// <see cref="SignIn"/>, where a sign-in that a person completes gets a name of its own.
    /// </summary>
    internal static HostTokens Issued(DateTimeOffset? expiresAt, string? refreshToken = RefreshToken) =>
        new(ConnectedIndex.Settings.Address.ToString(), ConnectedIndex.Settings.ClientId, AccessToken, refreshToken, expiresAt, TokenAddress, SignIn);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        string address = request.RequestUri!.GetLeftPart(UriPartial.Path);
        IReadOnlyDictionary<string, string> form = request.Content is null
            ? new Dictionary<string, string>()
            : Parameters(await request.Content.ReadAsStringAsync(cancellationToken));
        Requests.Add(new(request.Method.Method, address, request.Headers.Authorization?.Parameter, form));
        if (Instead.TryGetValue(address, out Func<HttpResponseMessage>? other))
        {
            return other();
        }

        if (address == "https://epic.test/api/identity")
        {
            return request.Headers.Authorization?.Parameter == _validAccessToken
                ? Json(200, """{"iss":"https://login.test/tenant-one","sub":"05cc5d26-1310-491b-88fc-3ac40b30b347"}""")
                : Challenge();
        }

        if (address == CatalogAddress)
        {
            return request.Headers.Authorization?.Parameter == _validAccessToken ? Json(200, """{"workspaces":[],"indexes":[]}""") : Challenge();
        }

        if (address == MetadataChallenge)
        {
            return Json(200, $$"""
                {"resource":"{{Resource}}","authorization_servers":[{{List(AuthorizationServers)}}],"scopes_supported":[{{List(Scopes)}}],
                 "bearer_methods_supported":["header"]}
                """);
        }

        if (address == MetadataLocation)
        {
            string methods = ProofKeyMethods is null ? "" : $""","code_challenge_methods_supported":[{List(ProofKeyMethods)}]""";
            methods += OfferedScopes is null ? "" : $""","scopes_supported":[{List(OfferedScopes)}]""";
            return Json(200, $$"""
                {"issuer":"{{StatedIssuer}}","authorization_endpoint":"{{StatedAuthorizationEndpoint}}","token_endpoint":"{{StatedTokenEndpoint}}",
                 "authorization_response_iss_parameter_supported":{{(NamesIssuerInAnswer ? "true" : "false")}}{{methods}}}
                """);
        }

        if (address != TokenAddress.AbsoluteUri)
        {
            return Json(404, "{}");
        }

        if (BeforeTokenAnswer is { } wait)
        {
            await wait(cancellationToken);
        }

        return TokenAnswer?.Invoke() ?? Tokens(form);
    }

    private HttpResponseMessage Challenge()
    {
        var response = new HttpResponseMessage(HttpStatusCode.Unauthorized);
        response.Headers.WwwAuthenticate.Add(MetadataChallenge is null
            ? new AuthenticationHeaderValue("Bearer")
            : new AuthenticationHeaderValue("Bearer", $"{ChallengeStart}resource_metadata=\"{MetadataChallenge}\""));
        return response;
    }

    private HttpResponseMessage Tokens(IReadOnlyDictionary<string, string> form)
    {
        bool accepted = form.GetValueOrDefault("client_id") == ConnectedIndex.Settings.ClientId && form.GetValueOrDefault("grant_type") switch
        {
            "authorization_code" => Authorization is not null && form.GetValueOrDefault("code") == Code
                && form.GetValueOrDefault("redirect_uri") == Authorization["redirect_uri"]
                && Base64Url.EncodeToString(SHA256.HashData(Encoding.ASCII.GetBytes(form.GetValueOrDefault("code_verifier", ""))))
                    == Authorization["code_challenge"],
            "refresh_token" => form.GetValueOrDefault("refresh_token") == _validRefreshToken,
            _ => false
        };
        if (!accepted)
        {
            return Json(400, """{"error":"invalid_grant","error_description":"The grant is not valid."}""");
        }

        // A refresh token is valid once: every answer brings the next one.
        if (form["grant_type"] == "refresh_token")
        {
            (_validAccessToken, _validRefreshToken) = (RenewedAccessToken, RenewedRefreshToken);
        }

        return Json(200, Grant(_validAccessToken, _validRefreshToken));
    }

    /// <summary>
    /// Gives the body of a token answer.
    /// </summary>
    internal static string Grant(string accessToken, string? refreshToken, string tokenType = "Bearer") =>
        $$"""{"token_type":"{{tokenType}}","access_token":"{{accessToken}}","expires_in":3600"""
        + (refreshToken is null ? "}" : $$""","refresh_token":"{{refreshToken}}"}""");

    internal static HttpResponseMessage Json(int status, string body) =>
        new((HttpStatusCode)status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static string List(IEnumerable<string> values) => string.Join(',', values.Select(value => $"\"{value}\""));

    private static Dictionary<string, string> Parameters(string encoded) => encoded.Split('&', StringSplitOptions.RemoveEmptyEntries)
        .Select(pair => pair.Split('=', 2))
        .ToDictionary(pair => Uri.UnescapeDataString(pair[0].Replace('+', ' ')), pair => Uri.UnescapeDataString(pair[1].Replace('+', ' ')));
}

/// <summary>
/// A request that the host or the authorization server received during a sign-in.
/// </summary>
/// <param name="Method">The HTTP method.</param>
/// <param name="Address">The address without its query.</param>
/// <param name="Token">The bearer token, if the request carried one.</param>
/// <param name="Form">The fields of the form, if the request carried one.</param>
internal sealed record SignInRequest(string Method, string Address, string? Token, IReadOnlyDictionary<string, string> Form);

/// <summary>
/// Keeps a sign-in in memory, where a test can read and replace it. The test that makes it disposes it, after the
/// services that use it: they get it as an instance, so they do not own it.
/// </summary>
internal sealed class MemoryHostTokenStore : IHostTokenStore, IDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    internal HostTokens? Tokens { get; set; }

    /// <summary>
    /// Gets or sets what happens while a caller waits for the lock, to play another process that replaces the sign-in.
    /// </summary>
    internal Action? WhileWaiting { get; set; }

    /// <summary>
    /// Gets or sets what happens when a caller asks for the lock, before it waits for it.
    /// </summary>
    internal Action? LockRequested { get; set; }

    /// <summary>
    /// Gets or sets what a write or a removal throws instead, to play a sign-in that cannot be changed on this PC.
    /// </summary>
    internal Exception? Failure { get; set; }

    /// <summary>
    /// Gets or sets what a read throws instead, to play a kept sign-in that cannot be read on this PC now.
    /// </summary>
    internal Exception? ReadFailure { get; set; }

    public bool CanProtect { get; set; } = true;

    public Task<HostTokens?> ReadAsync(CancellationToken cancellationToken) =>
        ReadFailure is null ? Task.FromResult(Tokens) : Task.FromException<HostTokens?>(ReadFailure);

    public Task WriteAsync(HostTokens tokens)
    {
        if (Failure is not null)
        {
            return Task.FromException(Failure);
        }

        Tokens = tokens;
        return Task.CompletedTask;
    }

    public Task ClearAsync()
    {
        if (Failure is not null)
        {
            return Task.FromException(Failure);
        }

        Tokens = null;
        return Task.CompletedTask;
    }

    public async Task<IDisposable> LockAsync(CancellationToken cancellationToken)
    {
        LockRequested?.Invoke();
        await _gate.WaitAsync(cancellationToken);
        WhileWaiting?.Invoke();
        return new Hold(_gate);
    }

    /// <summary>
    /// Frees the lock. No caller may hold it or wait for it by then.
    /// </summary>
    public void Dispose() => _gate.Dispose();

    private sealed class Hold(SemaphoreSlim gate) : IDisposable
    {
        public void Dispose() => gate.Release();
    }
}

/// <summary>
/// A clock that stands still.
/// </summary>
internal sealed class StoppedClock(DateTimeOffset now) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => now;
}
