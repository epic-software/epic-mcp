using Epic.Infra.Hosted.Addressing;
using Epic.Infra.Hosted.Http;

namespace Epic.Infra.Hosted.SignIn.Discovery;

/// <summary>
/// Finds out from a host where a person signs in to use it, without knowing who operates the host or which identity
/// provider it uses.
/// </summary>
/// <remarks>
/// <para>
/// The host is asked for a protected path without a token. Its answer names its protected-resource metadata
/// (RFC 9728), which names the authorization server and the scopes. The authorization server publishes its endpoints
/// (RFC 8414, or OpenID Connect Discovery).
/// </para>
/// <para>
/// Everything read here is untrusted until checked: the metadata must come from the configured address and describe a
/// resource on it, the authorization server must state the identifier that the host named, and every address must use
/// TLS. A sign-in that fails one of these checks would hand a code or a token to a party the person did not choose.
/// </para>
/// </remarks>
/// <param name="settings">What connects local Epic to the host.</param>
/// <param name="http">Sends the requests.</param>
internal sealed class HostSignInDiscovery(HostSettings settings, SignInHttp http)
{
    private const string ProofKeyMethod = "S256";

    // OpenID Connect Core, section 11: the scope that asks for a refresh token.
    private const string RenewalScope = "offline_access";

    /// <summary>
    /// Reads the sign-in metadata of the host and of its authorization server.
    /// </summary>
    /// <param name="protectedPath">A path of the host that needs a token.</param>
    /// <param name="requestRenewal">Whether to request offline access for a saved sign-in.</param>
    /// <param name="cancellationToken">Cancels the requests.</param>
    /// <returns>Where and for what to sign in.</returns>
    /// <exception cref="HostSignInException">The host or its authorization server gave metadata that local Epic does not accept.</exception>
    /// <exception cref="HostUnavailableException">One of them could not be reached. The message names it.</exception>
    internal async Task<SignInEndpoints> FindAsync(string protectedPath, bool requestRenewal, CancellationToken cancellationToken)
    {
        Uri metadata = await ChallengeAsync(protectedPath, cancellationToken).ConfigureAwait(false);
        (string issuer, string resource, IReadOnlyList<string> scopes) = await ResourceAsync(metadata, cancellationToken).ConfigureAwait(false);
        if (settings.IdentityIssuer is { } expected && issuer != expected)
        {
            throw new HostSignInException("The host did not name the configured Epic Identity issuer.");
        }

        SignInEndpoints endpoints = await AuthorizationServerAsync(issuer, scopes, requestRenewal, cancellationToken).ConfigureAwait(false);
        return settings.IdentityIssuer is null ? endpoints : endpoints with { Resource = resource };
    }

    private async Task<Uri> ChallengeAsync(string protectedPath, CancellationToken cancellationToken)
    {
        SignInAnswer answer = await http.GetAsync(settings.Address.Resolve(protectedPath), cancellationToken).ConfigureAwait(false);
        if (answer.Status != 401 || answer.MetadataAddress is null)
        {
            throw new HostSignInException($"{settings.Address} did not say how to sign in. It answered a request without a token with status "
                + $"{answer.Status}, where a host answers 401 and names its sign-in metadata.");
        }

        return Uri.TryCreate(answer.MetadataAddress, UriKind.Absolute, out Uri? metadata) && settings.Address.Owns(metadata)
            ? metadata
            : throw new HostSignInException($"{settings.Address} names sign-in metadata at another address. Local Epic reads it from the host only.");
    }

    private async Task<(string AuthorizationServer, string Resource, IReadOnlyList<string> Scopes)> ResourceAsync(Uri metadata, CancellationToken cancellationToken)
    {
        SignInAnswer answer = await http.GetAsync(metadata, cancellationToken).ConfigureAwait(false);
        if (answer.Status != 200 || answer.Json is null)
        {
            throw new HostSignInException($"{settings.Address} gave no sign-in metadata (status {answer.Status}).");
        }

        if (!Uri.TryCreate(answer.Text("resource"), UriKind.Absolute, out Uri? resource) || !settings.Address.Owns(resource)
            || resource.UserInfo.Length != 0 || resource.Fragment.Length != 0)
        {
            throw new HostSignInException($"The sign-in metadata of {settings.Address} describes another address than the host.");
        }

        IReadOnlyList<string> scopes = answer.Texts("scopes_supported") ?? [];
        if (!scopes.All(IsScope))
        {
            throw new HostSignInException($"The sign-in metadata of {settings.Address} names a scope that cannot be requested.");
        }

        return answer.Texts("authorization_servers") is [string first, ..]
            ? (first, resource.OriginalString, scopes)
            : throw new HostSignInException($"The sign-in metadata of {settings.Address} names no authorization server.");
    }

    private async Task<SignInEndpoints> AuthorizationServerAsync(string issuer, IReadOnlyList<string> scopes, bool requestRenewal,
        CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(issuer, UriKind.Absolute, out Uri? address) || address.Scheme != Uri.UriSchemeHttps
            || address.Query.Length != 0 || address.Fragment.Length != 0)
        {
            throw new HostSignInException($"{settings.Address} names an authorization server whose address local Epic does not accept.");
        }

        SignInAnswer metadata = await MetadataAsync(address, cancellationToken).ConfigureAwait(false);

        // RFC 8414, section 3.3: metadata that states another issuer belongs to another authorization server.
        if (!string.Equals(metadata.Text("issuer"), issuer, StringComparison.Ordinal))
        {
            throw new HostSignInException($"The metadata of the authorization server {SignInHttp.Shown(address)} states another issuer. "
                + "Local Epic does not sign in there.");
        }

        if (metadata.Texts("code_challenge_methods_supported") is { } methods && !methods.Contains(ProofKeyMethod, StringComparer.Ordinal))
        {
            throw new HostSignInException($"The authorization server {SignInHttp.Shown(address)} does not support the proof key (PKCE, S256) "
                + "that local Epic signs in with.");
        }

        Uri authorize = Endpoint(metadata, "authorization_endpoint", address);
        Uri token = Endpoint(metadata, "token_endpoint", address);
        if (settings.IdentityIssuer is not null &&
            (authorize.GetLeftPart(UriPartial.Authority) != address.GetLeftPart(UriPartial.Authority) ||
             token.GetLeftPart(UriPartial.Authority) != address.GetLeftPart(UriPartial.Authority)))
        {
            throw new HostSignInException("The Epic Identity endpoints must belong to the configured issuer.");
        }

        IReadOnlyList<string> requested = requestRenewal
            ? WithRenewal(scopes, metadata.Texts("scopes_supported"))
            : scopes.Where(scope => scope != RenewalScope).ToArray();
        Uri? revoke = null;
        if (settings.IdentityIssuer is not null && metadata.Text("revocation_endpoint") is not null)
        {
            revoke = Endpoint(metadata, "revocation_endpoint", address);
            if (revoke.GetLeftPart(UriPartial.Authority) != address.GetLeftPart(UriPartial.Authority))
            {
                throw new HostSignInException("The revocation endpoint must belong to the configured issuer.");
            }
        }
        return new(issuer, authorize, token, requested, metadata.Flag("authorization_response_iss_parameter_supported"))
        {
            RevocationEndpoint = revoke
        };
    }

    // The host says what its tokens are for. Whether a sign-in can be renewed without the person is between local Epic
    // and the authorization server, so that server's own metadata decides it, and a host need not name the scope.
    // Without a scope of the host nothing is added: the request then leaves the scope to the authorization server.
    private static IReadOnlyList<string> WithRenewal(IReadOnlyList<string> scopes, IReadOnlyList<string>? offered) =>
        scopes.Count != 0 && !scopes.Contains(RenewalScope, StringComparer.Ordinal) && offered is not null
            && offered.Contains(RenewalScope, StringComparer.Ordinal)
            ? [.. scopes, RenewalScope]
            : scopes;

    private async Task<SignInAnswer> MetadataAsync(Uri issuer, CancellationToken cancellationToken)
    {
        string origin = issuer.GetLeftPart(UriPartial.Authority);
        string path = issuer.AbsolutePath.TrimEnd('/');

        // RFC 8414, sections 3.1 and 5, then OpenID Connect Discovery, which appends where RFC 8414 inserts.
        string[] candidates =
        [
            $"{origin}/.well-known/oauth-authorization-server{path}",
            $"{origin}/.well-known/openid-configuration{path}",
            $"{origin}{path}/.well-known/openid-configuration"
        ];
        foreach (string candidate in candidates.Distinct(StringComparer.Ordinal))
        {
            try
            {
                SignInAnswer answer = await http.GetAsync(new(candidate), cancellationToken).ConfigureAwait(false);
                if (answer.Status == 200 && answer.Json is not null)
                {
                    return answer;
                }
            }
            catch (HostUnavailableException elsewhere) when (elsewhere.Reason is HostUnavailableReason.Redirected or HostUnavailableReason.AnswerTooLarge)
            {
                // The server is there and has no metadata at this address: it sends the caller to a page, or answers
                // with one. That says no more than a 404 does, and each server publishes at one of the three places.
            }
        }

        throw new HostSignInException($"The authorization server {SignInHttp.Shown(issuer)} publishes no metadata that local Epic can read.");
    }

    private static Uri Endpoint(SignInAnswer metadata, string name, Uri issuer) =>
        Uri.TryCreate(metadata.Text(name), UriKind.Absolute, out Uri? endpoint) && endpoint.Scheme == Uri.UriSchemeHttps && endpoint.Fragment.Length == 0
            ? endpoint
            : throw new HostSignInException($"The authorization server {SignInHttp.Shown(issuer)} states no usable '{name}'.");

    // RFC 6749, section 3.3: a scope is visible ASCII without a space, a quote or a backslash.
    private static bool IsScope(string scope) => scope.Length is > 0 and <= 256 && scope.All(static c => c is >= '!' and <= '~' and not '"' and not '\\');
}
