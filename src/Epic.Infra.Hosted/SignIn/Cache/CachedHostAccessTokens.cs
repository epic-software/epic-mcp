using System.Diagnostics.CodeAnalysis;
using Epic.Infra.Hosted.Addressing;
using Epic.Infra.Hosted.Http;
using Epic.Infra.Hosted.SignIn.Flow;

namespace Epic.Infra.Hosted.SignIn.Cache;

/// <summary>
/// Supplies the access token from the kept sign-in and renews it without the person, as long as the authorization
/// server accepts the refresh token.
/// </summary>
/// <remarks>
/// <para>
/// It never opens a browser. When there is no sign-in, or the refresh token is refused, it answers that the person
/// has to sign in, and the connection reports that with the command to run.
/// </para>
/// <para>
/// A token that it gives after the host refused one comes from the same sign-in as the refused one. Every running
/// local Epic of the person reads the same kept sign-in, and the sign-in command can replace it at any moment, with
/// the sign-in of the same person or of another one. When that happened, it gives no token and reports that the
/// sign-in changed (<see cref="HostUnavailableReason.SignInChanged"/>), so a request that was sent as one sign-in is
/// never sent again as another. It is also another token than the refused one. When the authorization server answers
/// the renewal with the refused token again, that answer is kept and no token is given, so the person signs in again.
/// A renewal before a token expires has no such rule: nothing was refused then.
/// </para>
/// <para>
/// When the kept sign-in cannot be read, written or removed now, the store reports it as unavailable
/// (<see cref="HostUnavailableReason.KeptSignInUnavailable"/>), and that reaches the caller as it is: nothing was sent
/// to the host.
/// </para>
/// <para>
/// Once a renewal holds the lock of the kept sign-in, it runs to its end whatever the caller does. An authorization
/// server that rotates refresh tokens has spent the old one as soon as it answers, so its answer is kept also when
/// the call that started the renewal was cancelled, unless writing it fails as well. The renewal has a budget of its
/// own, shorter than the time that another holder waits for the lock, so a holder that waits behind one renewal gets
/// it. Renewals that queue behind each other while the authorization server does not answer can still outlast a
/// waiter, which then reports the kept sign-in as unavailable.
/// </para>
/// </remarks>
/// <param name="settings">What connects local Epic to the host.</param>
/// <param name="store">Keeps the sign-in.</param>
/// <param name="tokenEndpoint">Renews the tokens.</param>
/// <param name="clock">Tells whether the access token is about to expire.</param>
internal sealed class CachedHostAccessTokens(HostSettings settings, IHostTokenStore store, TokenEndpoint tokenEndpoint, TimeProvider clock)
    : IHostAccessTokens
{
    // A token that can be renewed and expires within this time is renewed first, so that it does not expire on its way
    // to the host.
    private static readonly TimeSpan s_margin = TimeSpan.FromSeconds(60);

    /// <summary>
    /// The time a renewal gets at the authorization server while it holds the lock: less than the 20 seconds that
    /// <see cref="ProtectedHostTokenStore"/> lets another holder wait for the lock.
    /// </summary>
    internal static readonly TimeSpan RenewalBudget = TimeSpan.FromSeconds(15);

    /// <inheritdoc/>
    public async ValueTask<HostAccess?> CurrentAsync(CancellationToken cancellationToken)
    {
        HostTokens? tokens = await store.ReadAsync(cancellationToken).ConfigureAwait(false);
        return tokens is null || !IsExpiring(tokens)
            ? Access(tokens)
            : await RenewAsync(null, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    ValueTask<HostAccess?> IHostAccessTokens.RenewAsync(HostAccess refused, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(refused);
        return new(RenewAsync(refused, cancellationToken));
    }

    // The caller's token ends only the wait: for the lock, and then for the renewal, which goes on and releases the
    // lock when it is done. Without a refused access, the renewal is the one before a token expires.
    private async Task<HostAccess?> RenewAsync(HostAccess? refused, CancellationToken cancellationToken)
    {
        IDisposable hold = await store.LockAsync(cancellationToken).ConfigureAwait(false);
        return await RenewHeldAsync(hold, refused).WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task<HostAccess?> RenewHeldAsync(IDisposable hold, HostAccess? refused)
    {
        using (hold)
        {
            return await RenewAsync(refused).ConfigureAwait(false);
        }
    }

    private async Task<HostAccess?> RenewAsync(HostAccess? refused)
    {
        HostTokens? tokens = await store.ReadAsync(CancellationToken.None).ConfigureAwait(false);
        if (tokens is null)
        {
            return null;
        }

        // The person signed in again while the request was at the host, perhaps as somebody else. The request that
        // the host refused was sent as the earlier sign-in, so no token of this one answers for it, and the refresh
        // token of this one is not spent for it.
        if (refused is not null && !string.Equals(tokens.SignIn, refused.SignIn, StringComparison.Ordinal))
        {
            throw new HostUnavailableException(HostUnavailableReason.SignInChanged);
        }

        // Another local Epic of this person renewed the sign-in while this one waited. A refresh token is often
        // valid once, so using the stale one now would end the sign-in for both.
        if (!string.Equals(tokens.AccessToken, refused?.Token, StringComparison.Ordinal) && !IsExpiring(tokens))
        {
            return Access(tokens);
        }

        if (tokens.RefreshToken is null)
        {
            return null;
        }

        TokenGrant? grant;
        using var budget = new CancellationTokenSource(RenewalBudget, clock);
        try
        {
            grant = await tokenEndpoint.RefreshAsync(tokens.TokenEndpoint, settings.ClientId, tokens.RefreshToken, budget.Token)
                .ConfigureAwait(false);
        }
        catch (Exception failure) when (failure is HostUnavailableException or HostSignInException
            || (failure is OperationCanceledException && budget.IsCancellationRequested))
        {
            // The request to the host was not sent, so nothing was stored there, whatever became of the refresh.
            throw new HostUnavailableException(HostUnavailableReason.SignInUnavailable, failure);
        }

        if (grant is null)
        {
            await store.ClearAsync().ConfigureAwait(false);
            return null;
        }

        // The renewed sign-in keeps its name: it is the same sign-in with new tokens.
        HostTokens renewed = tokens with
        {
            AccessToken = grant.AccessToken,
            RefreshToken = grant.RefreshToken ?? tokens.RefreshToken,
            ExpiresAt = grant.Lifetime is { } lifetime ? clock.GetUtcNow() + lifetime : null
        };
        await store.WriteAsync(renewed).ConfigureAwait(false);

        // The authorization server gave the token again that the host just refused. What it answered is kept all the
        // same, because it may have replaced the refresh token with this answer. But the host would refuse the token
        // a second time, so there is none to send the request with.
        return refused is not null && string.Equals(renewed.AccessToken, refused.Token, StringComparison.Ordinal) ? null : Access(renewed);
    }

    [return: NotNullIfNotNull(nameof(tokens))]
    private static HostAccess? Access(HostTokens? tokens) => tokens is null ? null : new(tokens.AccessToken, tokens.SignIn);

    // Without a refresh token nothing can renew the access token, so there is no early renewal to make room for, and the
    // token is used until it expires.
    private bool IsExpiring(HostTokens tokens) =>
        tokens.ExpiresAt is { } expiry && (tokens.RefreshToken is null ? expiry : expiry - s_margin) <= clock.GetUtcNow();
}
