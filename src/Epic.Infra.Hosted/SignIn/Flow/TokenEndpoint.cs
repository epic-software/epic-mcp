namespace Epic.Infra.Hosted.SignIn.Flow;

/// <summary>
/// Exchanges a code or a refresh token for tokens at the token endpoint of an authorization server, as a public
/// client: local Epic holds no client secret.
/// </summary>
/// <remarks>
/// No message made here holds a code, a verifier or a token. What an authorization server says about a refusal is
/// shortened to one line of visible characters before a person reads it.
/// </remarks>
/// <param name="http">Sends the requests.</param>
internal sealed class TokenEndpoint(SignInHttp http)
{
    private const int MaximumReasonLength = 300;

    /// <summary>
    /// Exchanges the code of a sign-in for tokens.
    /// </summary>
    /// <exception cref="HostSignInException">The authorization server refused the code or gave no usable tokens.</exception>
    internal async Task<TokenGrant> RedeemAsync(Uri endpoint, string clientId, string code, ProofKey proofKey, Uri redirect,
        CancellationToken cancellationToken)
    {
        SignInAnswer answer = await http.PostFormAsync(endpoint,
        [
            new("grant_type", "authorization_code"),
            new("code", code),
            new("redirect_uri", redirect.AbsoluteUri),
            new("client_id", clientId),
            new("code_verifier", proofKey.Verifier)
        ], cancellationToken).ConfigureAwait(false);
        if (answer.Status != 200)
        {
            throw new HostSignInException($"The authorization server refused the sign-in (status {answer.Status}){Reason(answer)}");
        }

        return TokenGrant.From(answer) ?? throw new HostSignInException("The authorization server gave no token that local Epic can use.");
    }

    /// <summary>
    /// Exchanges a refresh token for new tokens.
    /// </summary>
    /// <returns>
    /// The new tokens, or <see langword="null"/> when the authorization server says that it refuses the refresh token, so
    /// the person has to sign in again.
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
    // other codes are about the request or the client, which a new sign-in does not repair. Microsoft Entra adds
    // interaction_required, for a step that only the person can take, such as a second factor. An answer without a code
    // does not come from the authorization server as RFC 6749 describes it: a proxy on the way can answer with the same
    // status and a page of its own.
    private static bool RefusesRefreshToken(SignInAnswer answer) => answer.Text("error") is "invalid_grant" or "interaction_required";

    // The error code and description of RFC 6749, section 5.2, as one line that is safe to print in a terminal.
    private static string Reason(SignInAnswer answer)
    {
        string reason = string.Join(": ", new[] { answer.Text("error"), answer.Text("error_description") }
            .Select(Printable).Where(static part => part.Length != 0));
        return reason.Length == 0 ? "." : $": {reason}";
    }

    /// <summary>
    /// Reduces text of an authorization server to one line of visible ASCII characters.
    /// </summary>
    internal static string Printable(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return "";
        }

        string line = string.Join(' ', new string([.. text.Select(static c => c is >= ' ' and <= '~' ? c : ' ')])
            .Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return line.Length <= MaximumReasonLength ? line : string.Concat(line.AsSpan(0, MaximumReasonLength - 3), "...");
    }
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
