using Epic.Infra.Hosted.Addressing;
using Epic.Infra.Hosted.Http;
using Epic.Infra.Hosted.SignIn.Flow;

namespace Epic.Infra.Hosted.SignIn.Cache;

/// <summary>
/// Supplies the access token from the kept sign-in and renews it without the person, as long as the authorization
/// server accepts the refresh token.
/// </summary>
/// <remarks>
/// It never opens a browser. When there is no sign-in, or the refresh token is refused, it answers that the person
/// has to sign in, and the connection reports that with the command to run.
/// </remarks>
/// <param name="settings">What connects local Epic to the host.</param>
/// <param name="store">Keeps the sign-in.</param>
/// <param name="tokenEndpoint">Renews the tokens.</param>
/// <param name="clock">Tells whether the access token is about to expire.</param>
internal sealed class CachedHostAccessTokens(HostSettings settings, IHostTokenStore store, TokenEndpoint tokenEndpoint, TimeProvider clock)
    : IHostAccessTokens
{
    // A token that expires within this time is renewed first, so that it does not expire on its way to the host.
    private static readonly TimeSpan s_margin = TimeSpan.FromSeconds(60);

    /// <inheritdoc/>
    public ValueTask<string?> CurrentAsync(CancellationToken cancellationToken)
    {
        HostTokens? tokens = store.Read();
        return tokens is null || !IsExpiring(tokens) ? new(tokens?.AccessToken) : new(RenewAsync(tokens.AccessToken, cancellationToken));
    }

    /// <inheritdoc/>
    ValueTask<string?> IHostAccessTokens.RenewAsync(string refused, CancellationToken cancellationToken) =>
        new(RenewAsync(refused, cancellationToken));

    private async Task<string?> RenewAsync(string stale, CancellationToken cancellationToken)
    {
        using IDisposable hold = await store.LockAsync(cancellationToken).ConfigureAwait(false);
        HostTokens? tokens = store.Read();
        if (tokens is null)
        {
            return null;
        }

        // Another local Epic of this person renewed the sign-in while this one waited. A refresh token is often
        // valid once, so using the stale one now would end the sign-in for both.
        if (!string.Equals(tokens.AccessToken, stale, StringComparison.Ordinal) && !IsExpiring(tokens))
        {
            return tokens.AccessToken;
        }

        if (tokens.RefreshToken is null)
        {
            return null;
        }

        TokenGrant? grant;
        try
        {
            grant = await tokenEndpoint.RefreshAsync(tokens.TokenEndpoint, settings.ClientId, tokens.RefreshToken, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception failure) when (failure is HostUnavailableException or HostSignInException)
        {
            // The request to the host was not sent, so nothing was stored there, whatever became of the refresh.
            throw new HostUnavailableException(HostUnavailableReason.SignInUnavailable, failure);
        }

        if (grant is null)
        {
            store.Clear();
            return null;
        }

        store.Write(tokens with
        {
            AccessToken = grant.AccessToken,
            RefreshToken = grant.RefreshToken ?? tokens.RefreshToken,
            ExpiresAt = grant.Lifetime is { } lifetime ? clock.GetUtcNow() + lifetime : null
        });
        return grant.AccessToken;
    }

    private bool IsExpiring(HostTokens tokens) => tokens.ExpiresAt is { } expiry && expiry - s_margin <= clock.GetUtcNow();
}
