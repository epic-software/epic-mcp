using System.Buffers;
using System.Text;
using System.Text.Json;
using Epic.Infra.Hosted.SignIn;

namespace Epic.Index.Data.Remote.Api;

/// <summary>
/// Hands the connection the access tokens of the signed-in person and keeps the ones it handed out, for one call of
/// the Index API. What the host answered is held against them before it goes to a person, a model, the log or a file.
/// </summary>
/// <remarks>
/// <para>
/// A host, or a gateway in front of it, can repeat the credential it was sent, in the text of a refusal and in the
/// values of a good answer. No form tells a token from other text: a token can be letters, digits and hyphens, as a
/// trace ID is. So the check is made against the tokens themselves, and those are exactly the ones this object handed
/// out: the one a call starts with and the one a renewal after a refusal produced.
/// </para>
/// <para>
/// There are two measures. The message of a refusal is a sentence that local Epic can replace with its own, so a short
/// run of a token is enough to leave it out (<see cref="AppearIn"/>). A good answer holds what people wrote, and that
/// can be a document about tokens, so only a token or a long run of the part that is its own counts there
/// (<see cref="AreRepeatedIn(ReadOnlySpan{byte})"/>).
/// </para>
/// <para>
/// The tokens are kept for the one call that this object serves and are written nowhere.
/// </para>
/// </remarks>
/// <param name="tokens">The source of the access token.</param>
internal sealed class SentTokens(IHostAccessTokens tokens) : IHostAccessTokens
{
    /// <summary>
    /// The shortest run of characters of a token that counts as the token in the message of a refusal. A run this long
    /// does not stand in a message by chance, and a host that cuts a token short still repeats a run of it. A shorter
    /// token counts whole.
    /// </summary>
    internal const int TelltaleLength = 12;

    /// <summary>
    /// The shortest run of characters that counts as the token in a good answer. It is taken from the part of the token
    /// that is its own: what follows the first dot, or the whole of a token without a dot.
    /// </summary>
    /// <remarks>
    /// A JWT starts with the same header in every token of a host, up to its first dot. A document that shows a sample
    /// token shares that part with the token of the person who reads it, and it stays readable.
    /// </remarks>
    internal const int RepeatedLength = 32;

    // Every run of the repeated length holds one whole block of this length that starts at a multiple of it.
    private const int BlockLength = RepeatedLength / 2;

    private readonly List<SentToken> _sent = [];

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
    /// Tells whether the message of a refusal holds a token that this call sent, or a run of at least
    /// <see cref="TelltaleLength"/> characters of one.
    /// </summary>
    /// <param name="text">The text, in the form in which it would go on.</param>
    /// <returns><see langword="true"/> when the text must not go on.</returns>
    internal bool AppearIn(ReadOnlySpan<char> text)
    {
        foreach (SentToken token in _sent)
        {
            int run = Math.Min(token.Text.Length, TelltaleLength);
            for (int start = 0; start + run <= token.Text.Length; start++)
            {
                if (text.Contains(token.Text.AsSpan(start, run), StringComparison.Ordinal))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// Tells whether a text of a good answer holds a token that this call sent, or a run of at least
    /// <see cref="RepeatedLength"/> characters of the part that is its own.
    /// </summary>
    /// <param name="text">The text as a caller would get it.</param>
    /// <returns><see langword="true"/> when the answer must not be used.</returns>
    internal bool AreRepeatedIn(ReadOnlySpan<char> text)
    {
        foreach (SentToken token in _sent)
        {
            if (Holds<char>(text, token.Text, token.OwnStart))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Tells the same of the bytes of a good answer. A token is ASCII, so its bytes are the same in every text of UTF-8.
    /// </summary>
    /// <param name="bytes">The bytes as a caller would get them.</param>
    /// <returns><see langword="true"/> when the answer must not be used.</returns>
    internal bool AreRepeatedIn(ReadOnlySpan<byte> bytes)
    {
        foreach (SentToken token in _sent)
        {
            if (Holds<byte>(bytes, token.Bytes, token.OwnStart))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Tells the same of a good answer in JSON, for each name and each text in it as it reads without its escapes.
    /// </summary>
    /// <remarks>
    /// Every text counts, also one in a member that local Epic does not know. Such a member reaches nobody, and a host
    /// that writes the token into one is a host that repeats credentials.
    /// </remarks>
    /// <param name="json">The JSON, which was read as a record before.</param>
    /// <returns><see langword="true"/> when the answer must not be used.</returns>
    internal bool AreRepeatedInJson(ReadOnlySpan<byte> json)
    {
        var reader = new Utf8JsonReader(json);
        while (reader.Read())
        {
            if (reader.TokenType is JsonTokenType.String or JsonTokenType.PropertyName
                && (reader.ValueIsEscaped ? AreRepeatedInEscaped(ref reader) : AreRepeatedIn(reader.ValueSpan)))
            {
                return true;
            }
        }

        return false;
    }

    private bool AreRepeatedInEscaped(ref Utf8JsonReader reader)
    {
        // A text without its escapes is never longer than with them.
        byte[] text = ArrayPool<byte>.Shared.Rent(reader.ValueSpan.Length);
        try
        {
            return AreRepeatedIn(text.AsSpan(0, reader.CopyString(text)));
        }
        catch (InvalidOperationException)
        {
            // Half of a surrogate pair. The reader of the record refuses that in a member it knows, so this text is in
            // a member that local Epic ignores.
            return false;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(text);
        }
    }

    private static bool Holds<T>(ReadOnlySpan<T> text, ReadOnlySpan<T> token, int ownStart) where T : IEquatable<T>
    {
        if (text.IndexOf(token) >= 0)
        {
            return true;
        }

        ReadOnlySpan<T> own = token[ownStart..];
        if (own.Length < RepeatedLength)
        {
            return false;
        }

        // A document can have 10 MiB, so not every run of it is looked up. One block out of each stretch is, and only
        // around a block that the token holds are the runs compared.
        for (int block = 0; block + BlockLength <= text.Length; block += BlockLength)
        {
            if (own.IndexOf(text.Slice(block, BlockLength)) < 0)
            {
                continue;
            }

            ReadOnlySpan<T> around = text[Math.Max(0, block - BlockLength)..Math.Min(text.Length, block + RepeatedLength)];
            for (int start = 0; start + RepeatedLength <= around.Length; start++)
            {
                if (own.IndexOf(around.Slice(start, RepeatedLength)) >= 0)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private HostAccess? Keep(HostAccess? access)
    {
        if (access is not null && !_sent.Exists(token => string.Equals(token.Text, access.Token, StringComparison.Ordinal)))
        {
            _sent.Add(new(access.Token));
        }

        return access;
    }

    // It is a class and not a record, so that no generated text form can put the token in a log.
    private sealed class SentToken(string text)
    {
        internal string Text { get; } = text;

        internal byte[] Bytes { get; } = Encoding.UTF8.GetBytes(text);

        // Where the part starts that only this token has: behind the first dot, or at the start of a token without one.
        internal int OwnStart { get; } = text.IndexOf('.', StringComparison.Ordinal) + 1;
    }
}
