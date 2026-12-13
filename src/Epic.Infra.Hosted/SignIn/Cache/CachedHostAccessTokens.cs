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
/// Every token that it gives for a request comes from one sign-in: the one that was kept when the request asked for its
/// first token. Every running local Epic of the person reads the same kept sign-in, and the sign-in command can replace
/// it at any moment, with the sign-in of the same person or of another one. A renewal can wait for that command, or for
/// another local Epic, so it reads the kept sign-in again once it holds the lock. When another sign-in is kept by then,
/// it gives no token and reports that the sign-in changed (<see cref="HostUnavailableReason.SignInChanged"/>). That
/// holds for the renewal before a token expires, when the request was not sent yet, as it does for the renewal after
/// the host refused a token: a request that one person started is never sent as another.
/// </para>
/// <para>
/// After a refusal the token is also another one than the refused one. When the authorization server answers the
/// renewal with the refused token again, that answer is kept and no token is given, so the person signs in again. A
/// renewal before a token expires has no such rule: nothing was refused then.
/// </para>
/// <para>
/// A sign-in that was kept before sign-ins had a name is the same one only while its token is the same. Without a name
/// nothing tells its renewal by another local Epic from the sign-in of somebody else, so a request that meets either
/// is not sent.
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
            : await RenewAsync(Access(tokens), isRefused: false, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    ValueTask<HostAccess?> IHostAccessTokens.RenewAsync(HostAccess refused, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(refused);
        return new(RenewAsync(refused, isRefused: true, cancellationToken));
    }

    // The access is the one that the request holds: the host refused its token, or the token is about to expire and was
    // not sent. The caller's token ends only the wait: for the lock, and then for the renewal, which goes on and
    // releases the lock when it is done.
    private async Task<HostAccess?> RenewAsync(HostAccess held, bool isRefused, CancellationToken cancellationToken)
    {
        IDisposable hold = await store.LockAsync(cancellationToken).ConfigureAwait(false);
        return await RenewLockedAsync(hold, held, isRefused).WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task<HostAccess?> RenewLockedAsync(IDisposable hold, HostAccess held, bool isRefused)
    {
        using (hold)
        {
            return await RenewAsync(held, isRefused).ConfigureAwait(false);
        }
    }

    private async Task<HostAccess?> RenewAsync(HostAccess held, bool isRefused)
    {
        HostTokens? tokens = await store.ReadAsync(CancellationToken.None).ConfigureAwait(false);
        if (tokens is null)
        {
            return null;
        }

        // The person signed in again while the request was at the host or waited for the lock, perhaps as somebody else.
        // The request belongs to the earlier sign-in, so no token of this one answers for it, and the refresh token of
        // this one is not spent for it.
        if (!IsSameSignIn(tokens, held))
        {
            throw new HostUnavailableException(HostUnavailableReason.SignInChanged);
        }

        // Another local Epic of this person renewed the sign-in while this one waited. A refresh token is often
        // valid once, so using the stale one now would end the sign-in for both.
        string? refusedToken = isRefused ? held.Token : null;
        if (!string.Equals(tokens.AccessToken, refusedToken, StringComparison.Ordinal) && !IsExpiring(tokens))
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
        return string.Equals(renewed.AccessToken, refusedToken, StringComparison.Ordinal) ? null : Access(renewed);
    }

    // The name tells the renewal of a sign-in from another sign-in. Two sign-ins without a name cannot be told apart by
    // it, so there only the token itself says that nothing changed.
    private static bool IsSameSignIn(HostTokens kept, HostAccess held) =>
        string.Equals(kept.SignIn, held.SignIn, StringComparison.Ordinal)
        && (held.SignIn is not null || string.Equals(kept.AccessToken, held.Token, StringComparison.Ordinal));

    [return: NotNullIfNotNull(nameof(tokens))]
    private static HostAccess? Access(HostTokens? tokens) => tokens is null ? null : new(tokens.AccessToken, tokens.SignIn);

    // Without a refresh token nothing can renew the access token, so there is no early renewal to make room for, and the
    // token is used until it expires.
    private bool IsExpiring(HostTokens tokens) =>
        tokens.ExpiresAt is { } expiry && (tokens.RefreshToken is null ? expiry : expiry - s_margin) <= clock.GetUtcNow();
}
