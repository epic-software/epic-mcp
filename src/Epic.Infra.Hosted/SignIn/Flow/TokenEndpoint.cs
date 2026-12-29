namespace Epic.Infra.Hosted.SignIn.Flow;

/// <summary>
/// Exchanges a code or a refresh token for tokens at the token endpoint of an authorization server, as a public
/// client: local Epic holds no client secret.
/// </summary>
/// <remarks>
/// No message made here holds a code, a verifier or a token, and none holds text of an answer, because an answer can
/// repeat what it was sent. A person reads the status and the words of <see cref="RefusalWords"/>.
/// </remarks>
/// <param name="http">Sends the requests.</param>
internal sealed class TokenEndpoint(SignInHttp http)
{
    internal async Task<bool> RevokeAsync(Uri endpoint, string clientId, string refreshToken, CancellationToken cancellationToken)
    {
        SignInAnswer answer = await http.PostFormAsync(endpoint,
        [
            new("token", refreshToken),
            new("token_type_hint", "refresh_token"),
            new("client_id", clientId)
        ], cancellationToken).ConfigureAwait(false);
        return answer.Status == 200;
    }

    /// <summary>
    /// Exchanges the code of a sign-in for tokens.
    /// </summary>
    /// <exception cref="HostSignInException">The authorization server refused the code or gave no usable tokens.</exception>
    internal async Task<TokenGrant> RedeemAsync(Uri endpoint, string clientId, string code, ProofKey proofKey, Uri redirect,
        string? resource, CancellationToken cancellationToken)
    {
        List<KeyValuePair<string, string>> form =
        [
            new("grant_type", "authorization_code"),
            new("code", code),
            new("redirect_uri", redirect.AbsoluteUri),
            new("client_id", clientId),
            new("code_verifier", proofKey.Verifier)
        ];
        if (resource is not null)
        {
            form.Add(new("resource", resource));
        }

        SignInAnswer answer = await http.PostFormAsync(endpoint, form, cancellationToken).ConfigureAwait(false);
        if (answer.Status != 200)
        {
            throw new HostSignInException(
                $"The authorization server refused the sign-in (status {answer.Status}): {RefusalWords.Of(answer.Text("error"))}");
        }

        return TokenGrant.From(answer) ?? throw new HostSignInException("The authorization server gave no token that local Epic can use.");
    }

    /// <summary>
    /// Exchanges a refresh token for new tokens.
    /// </summary>
    /// <returns>
    /// The new tokens, or <see langword="null"/> when the authorization server says that it refuses the refresh token or
    /// needs the person for a step, so the person has to sign in again.
    /// </returns>
    /// <exception cref="HostSignInException">
    /// The answer is neither tokens nor a refusal of the refresh token, so it does not tell whether the refresh token
    /// still works.
    /// </exception>
    internal async Task<TokenGrant?> RefreshAsync(Uri endpoint, string clientId, string refreshToken, CancellationToken cancellationToken)
    {
        SignInAnswer answer = await http.PostFormAsync(endpoint,
        [
            new("grant_type", "refresh_token"),
            new("refresh_token", refreshToken),
            new("client_id", clientId)
        ], cancellationToken).ConfigureAwait(false);
        return answer.Status switch
        {
            400 or 401 when RefusesRefreshToken(answer) => null,
            200 => TokenGrant.From(answer) ?? throw new HostSignInException("The authorization server gave no token that local Epic can use."),
            _ => throw new HostSignInException($"The authorization server could not renew the sign-in (status {answer.Status}).")
        };
    }

    // RFC 6749, section 5.2: the error code says what is refused, and only invalid_grant is about the refresh token. The
    // other codes of that section are about the request or the client, which a new sign-in does not repair. OpenID
    // Connect names three codes for a step that only the person can take: to sign in, to give consent, or another one
    // such as a second factor. An authorization server can answer a renewal with them, and until the person took the
    // step, every renewal fails. An answer without a code does not come from the authorization server as RFC 6749
    // describes it: a proxy on the way can answer with the same status and a page of its own.
    private static bool RefusesRefreshToken(SignInAnswer answer) =>
        answer.Text("error") is "invalid_grant" or "interaction_required" or "login_required" or "consent_required";
}

/// <summary>
/// The tokens of one answer of a token endpoint. It is a class and not a record, so that no generated text form can
/// put a token in a log.
/// </summary>
internal sealed class TokenGrant
{
    private TokenGrant(string accessToken, string? refreshToken, TimeSpan? lifetime)
    {
        AccessToken = accessToken;
        RefreshToken = refreshToken;
        Lifetime = lifetime;
    }

    internal string AccessToken { get; }

    internal string? RefreshToken { get; }

    /// <summary>
    /// Gets how long the access token is valid, if the authorization server said so.
    /// </summary>
    internal TimeSpan? Lifetime { get; }

    /// <summary>
    /// Reads the tokens from an answer (RFC 6749, section 5.1).
    /// </summary>
    /// <returns>The tokens, or <see langword="null"/> when the answer holds no bearer token that fits in a request header.</returns>
    internal static TokenGrant? From(SignInAnswer answer)
    {
        string? access = answer.Text("access_token");
        string? refresh = answer.Text("refresh_token");
        return IsToken(access) && string.Equals(answer.Text("token_type"), "Bearer", StringComparison.OrdinalIgnoreCase)
            && (refresh is null || IsToken(refresh))
            ? new(access!, refresh, answer.Seconds("expires_in"))
            : null;
    }

    // A token travels in a header or a form. Anything but visible ASCII would let an answer shape the next request.
    private static bool IsToken(string? token) => token is { Length: > 0 } && token.All(static c => c is >= '!' and <= '~');
}
