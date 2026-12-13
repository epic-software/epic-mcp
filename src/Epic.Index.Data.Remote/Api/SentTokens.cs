using Epic.Infra.Hosted.SignIn;

namespace Epic.Index.Data.Remote.Api;

/// <summary>
/// Hands the connection the access tokens of the signed-in person and keeps the ones it handed out, for one call of
/// the Index API. Text of the host's answer is held against them before it goes to a person, a model or the log.
/// </summary>
/// <remarks>
/// <para>
/// A host, or a gateway in front of it, can repeat the credential it was sent in the text of a refusal. No form tells
/// a token from other text: a token can be letters, digits and hyphens, as a trace ID is. So the check is made against
/// the tokens themselves, and those are exactly the ones this object handed out: the one a call starts with and the
/// one a renewal after a refusal produced.
/// </para>
/// <para>
/// The tokens are kept for the one call that this object serves and are written nowhere.
/// </para>
/// </remarks>
/// <param name="tokens">The source of the access token.</param>
internal sealed class SentTokens(IHostAccessTokens tokens) : IHostAccessTokens
{
    /// <summary>
    /// The shortest run of characters of a token that counts as the token. A run this long does not stand in a
    /// message by chance, and a host that cuts a token short still repeats a run of it. A shorter token counts whole.
    /// </summary>
    internal const int TelltaleLength = 12;

    private readonly List<string> _sent = [];

    /// <inheritdoc/>
    public async ValueTask<HostAccess?> CurrentAsync(CancellationToken cancellationToken) =>
        Keep(await tokens.CurrentAsync(cancellationToken).ConfigureAwait(false));

    /// <inheritdoc/>
    public async ValueTask<HostAccess?> RenewAsync(HostAccess refused, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(refused);
        Keep(refused);
        return Keep(await tokens.RenewAsync(refused, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>
    /// Tells whether a text holds a token that this call sent, or a run of at least <see cref="TelltaleLength"/>
    /// characters of one.
    /// </summary>
    /// <param name="text">The text, in the form in which it would go on.</param>
    /// <returns><see langword="true"/> when the text must not go on.</returns>
    internal bool AppearIn(ReadOnlySpan<char> text)
    {
        foreach (string token in _sent)
        {
            int run = Math.Min(token.Length, TelltaleLength);
            for (int start = 0; start + run <= token.Length; start++)
            {
                if (text.Contains(token.AsSpan(start, run), StringComparison.Ordinal))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private HostAccess? Keep(HostAccess? access)
    {
        if (access is not null && !_sent.Contains(access.Token, StringComparer.Ordinal))
        {
            _sent.Add(access.Token);
        }

        return access;
    }
}
