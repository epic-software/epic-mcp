using System.Security.Cryptography;
using System.Text;
using Epic.Infra.Hosted.Addressing;
using Epic.Infra.Hosted.Http;
using Epic.Infra.Hosted.SignIn.Cache;
using Epic.Infra.Hosted.SignIn.Discovery;
using Epic.Infra.Hosted.SignIn.Flow;

namespace Epic.Infra.Hosted.SignIn;

/// <summary>
/// Signs a person in to the configured host from this PC, and signs them out again.
/// </summary>
/// <remarks>
/// <para>
/// The sign-in is the authorization code flow for a native application (RFC 8252): the person signs in on the page of
/// the host's authorization server in their own browser, the browser comes back to this PC with a code, and the code
/// is exchanged for tokens with a proof key (PKCE, RFC 7636). Local Epic never sees a password and holds no client
/// secret.
/// </para>
/// <para>
/// It runs only where a person is watching: in a command they started. The process that an MCP client starts never
/// calls <see cref="SignInAsync"/>.
/// </para>
/// </remarks>
public sealed class HostSignIn
{
    /// <summary>
    /// How long a sign-in waits for the person to finish on the sign-in page.
    /// </summary>
    public static readonly TimeSpan DefaultWait = TimeSpan.FromMinutes(5);

    private readonly HostConnection _connection;
    private readonly HostSettings _settings;
    private readonly HostSignInDiscovery _discovery;
    private readonly TokenEndpoint _tokenEndpoint;
    private readonly IHostTokenStore _store;
    private readonly TimeProvider _clock;

    internal HostSignIn(HostConnection connection, HostSettings settings, HostSignInDiscovery discovery, TokenEndpoint tokenEndpoint, IHostTokenStore store,
        TimeProvider clock)
    {
        _connection = connection;
        _settings = settings;
        _discovery = discovery;
        _tokenEndpoint = tokenEndpoint;
        _store = store;
        _clock = clock;
    }

    /// <summary>
    /// Signs the person in and keeps the sign-in for local Epic.
    /// </summary>
    /// <param name="protectedPath">A path of the host that needs a token. The host's answer to it names how to sign in.</param>
    /// <param name="openSignInPage">Shows the sign-in page to the person, by opening a browser or by printing its address.</param>
    /// <param name="wait">How long to wait for the person.</param>
    /// <param name="cancellationToken">
    /// Ends the sign-in. After the code was redeemed it still ends the wait for a renewal in progress, but no longer the
    /// write of the sign-in.
    /// </param>
    /// <returns>A task that completes when the sign-in is kept.</returns>
    /// <exception cref="HostSignInException">
    /// The sign-in did not complete, or it could not be kept on this PC. The sign-in kept before, if any, stays.
    /// </exception>
    /// <exception cref="HostUnavailableException">The host or its authorization server could not be reached. The message names which.</exception>
    public async Task SignInAsync(string protectedPath, Action<Uri> openSignInPage, TimeSpan wait, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(openSignInPage);
        if (!_store.CanProtect)
        {
            throw new HostSignInException("Local Epic cannot protect a sign-in on this operating system yet, so it stores none. "
                + "Connected mode works on Windows for now.");
        }

        HostTokens tokens = await AuthorizeAsync(protectedPath, openSignInPage, wait, requestRenewal: true, cancellationToken).ConfigureAwait(false);

        // The lock is taken only now, so a running local Epic never waits for the person in the browser.
        try
        {
            using IDisposable hold = await _store.LockAsync(cancellationToken).ConfigureAwait(false);
            await _store.WriteAsync(tokens).ConfigureAwait(false);
        }
        catch (HostUnavailableException unavailable)
        {
            throw new HostSignInException("The authorization server signed you in, but local Epic could not keep the sign-in on this PC: "
                + "its file stayed in use by another program, or could not be written. The sign-in kept before, if any, stays. "
                + "Start the sign-in again.", unavailable);
        }
    }

    /// <summary>
    /// Removes the local sign-in before attempting revocation of a renewable Epic grant.
    /// </summary>
    /// <remarks>
    /// A renewal that a running local Epic has in progress is waited for, so that it cannot write back the sign-in
    /// that this removes.
    /// </remarks>
    /// <param name="cancellationToken">Ends the wait for a renewal in progress. The removal itself is not stopped.</param>
    /// <returns>False if local sign-out succeeded but Epic did not confirm revocation.</returns>
    /// <exception cref="HostSignInException">The sign-in could not be removed now. The kept sign-in, if any, stays.</exception>
    public async Task<bool> SignOutAsync(CancellationToken cancellationToken)
    {
        HostTokens? saved = null;
        try
        {
            using IDisposable hold = await _store.LockAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                saved = await _store.ReadAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (HostUnavailableException)
            {
                // A damaged record must still be removable.
            }
            await _store.ClearAsync().ConfigureAwait(false);
        }
        catch (HostUnavailableException unavailable)
        {
            throw new HostSignInException("Local Epic could not remove the sign-in from this PC: a file of it stayed in use by another "
                + "program. The kept sign-in, if any, stays. Run the sign-out again.", unavailable);
        }

        if (saved is not { RevocationEndpoint: { } endpoint, RefreshToken: { Length: > 0 } refresh })
        {
            return true;
        }
        if (!endpoint.IsAbsoluteUri || endpoint.Scheme != Uri.UriSchemeHttps ||
            endpoint.GetLeftPart(UriPartial.Authority) != saved.TokenEndpoint.GetLeftPart(UriPartial.Authority))
        {
            return false;
        }
        try
        {
            return await _tokenEndpoint.RevokeAsync(endpoint, saved.ClientId, refresh, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception failure) when (failure is HostUnavailableException or HostSignInException or OperationCanceledException)
        {
            return false;
        }
    }

    /// <summary>Signs in once and reads the Epic account from Platform without keeping credentials on this PC.</summary>
    public async Task<Guid> CheckIdentityAsync(Action<Uri> openSignInPage, TimeSpan wait, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(openSignInPage);
        const string Path = "/api/v1/me";
        if (string.IsNullOrEmpty(_settings.IdentityIssuer))
        {
            throw new HostSignInException("Specify the expected Epic Identity issuer with --issuer.");
        }

        HostTokens tokens = await AuthorizeAsync(Path, openSignInPage, wait, requestRenewal: false, cancellationToken).ConfigureAwait(false);
        HostAnswer answer = await _connection.ReadOnceAsync(Path, tokens.AccessToken, cancellationToken).ConfigureAwait(false);
        if (answer.Status == 200)
        {
            try
            {
                using var document = System.Text.Json.JsonDocument.Parse(answer.Body);
                var account = new SignInAnswer(answer.Status, null, document.RootElement);
                if (document.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object &&
                    Guid.TryParseExact(account.Text("accountId"), "D", out Guid subject) &&
                    subject != Guid.Empty)
                {
                    return subject;
                }
            }
            catch (System.Text.Json.JsonException)
            {
                // Report the same failure for an incomplete or unreadable account. Never repeat the response.
            }
        }

        throw new HostSignInException("Platform did not return a verified Epic account.");
    }

    private async Task<HostTokens> AuthorizeAsync(string protectedPath, Action<Uri> openSignInPage, TimeSpan wait,
        bool requestRenewal, CancellationToken cancellationToken)
    {
        SignInEndpoints endpoints = await _discovery.FindAsync(protectedPath, requestRenewal, cancellationToken).ConfigureAwait(false);
        var proofKey = ProofKey.Create();
        string state = ProofKey.Random();
        using var redirect = new LoopbackRedirect();
        openSignInPage(Request(endpoints, proofKey, state, redirect.Address));

        string code = Code(await AnswerAsync(redirect, wait, cancellationToken).ConfigureAwait(false), state, endpoints);
        TokenGrant grant = await _tokenEndpoint.RedeemAsync(endpoints.TokenEndpoint, _settings.ClientId, code, proofKey, redirect.Address,
            endpoints.Resource, cancellationToken).ConfigureAwait(false);
        // Every sign-in gets a name of its own. A request that the host refuses is sent again only as the sign-in that
        // sent it, and the name is how a running local Epic sees that this sign-in replaced the one it used.
        return new HostTokens(_settings.Address.ToString(), _settings.ClientId, grant.AccessToken, grant.RefreshToken,
            grant.Lifetime is { } lifetime ? _clock.GetUtcNow() + lifetime : null, endpoints.TokenEndpoint, Guid.NewGuid().ToString("N"))
        {
            RevocationEndpoint = endpoints.RevocationEndpoint
        };
    }

    private Uri Request(SignInEndpoints endpoints, ProofKey proofKey, string state, Uri redirect)
    {
        List<KeyValuePair<string, string>> parameters =
        [
            new("response_type", "code"),
            new("client_id", _settings.ClientId),
            new("redirect_uri", redirect.AbsoluteUri),
            new("state", state),
            new("code_challenge", proofKey.Challenge),
            new("code_challenge_method", "S256")
        ];
        if (endpoints.Resource is not null)
        {
            parameters.Add(new("resource", endpoints.Resource));
        }

        if (endpoints.Scopes.Count != 0)
        {
            parameters.Add(new("scope", string.Join(' ', endpoints.Scopes)));
        }

        string query = string.Join('&', parameters.Select(static pair => $"{pair.Key}={Uri.EscapeDataString(pair.Value)}"));
        return new(endpoints.AuthorizationEndpoint.AbsoluteUri + (endpoints.AuthorizationEndpoint.Query.Length == 0 ? "?" : "&") + query);
    }

    private static async Task<IReadOnlyDictionary<string, string>> AnswerAsync(LoopbackRedirect redirect, TimeSpan wait,
        CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(wait);
        try
        {
            return await redirect.ReceiveAsync(limit.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new HostSignInException("No answer of the sign-in page arrived in time. Nothing was stored. Start the sign-in again.");
        }
    }

    // What came in on the loopback address is untrusted: any program or page on this PC can send a request there.
    private static string Code(IReadOnlyDictionary<string, string> answer, string state, SignInEndpoints endpoints)
    {
        // Only the browser that this sign-in sent out knows the state. Anything else is somebody else's answer.
        if (!answer.TryGetValue("state", out string? returned)
            || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(returned), Encoding.UTF8.GetBytes(state)))
        {
            throw new HostSignInException("The answer that arrived does not belong to this sign-in. Nothing was stored. Start the sign-in again.");
        }

        // RFC 9207: an answer that names another issuer comes from another authorization server than the one asked.
        bool namesIssuer = answer.TryGetValue("iss", out string? issuer);
        if (namesIssuer ? !string.Equals(issuer, endpoints.Issuer, StringComparison.Ordinal) : endpoints.NamesIssuerInAnswer)
        {
            throw new HostSignInException("The answer does not come from the authorization server of the host. Nothing was stored.");
        }

        if (answer.TryGetValue("error", out string? error))
        {
            throw new HostSignInException($"The sign-in page refused the sign-in: {RefusalWords.Of(error)} Nothing was stored.");
        }

        return answer.TryGetValue("code", out string? code) && code.Length != 0
            ? code
            : throw new HostSignInException("The answer of the sign-in page holds no code. Nothing was stored.");
    }
}
