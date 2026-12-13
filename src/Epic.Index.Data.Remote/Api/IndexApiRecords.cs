using System.Text.Json;
using Epic.Index.Domain;
using Epic.Infra.Hosted.Http;

namespace Epic.Index.Data.Remote.Api;

// The calls of the operations beyond the first slice. A caller asks RequireAsync first. Two rules hold for each of
// them: an answer is used only when it is about what the request named, and no text of the host is passed on.
internal sealed partial class IndexApi
{
    private const string OctetStream = "application/octet-stream";

    /// <summary>
    /// Reads one record and checks that it is the one that was asked for.
    /// </summary>
    /// <param name="path">The path of the record.</param>
    /// <param name="query">The names and values of the query, as they are, or none.</param>
    /// <param name="isComplete">Tells whether the record holds every value it needs.</param>
    /// <param name="isAsked">Tells whether the record is about what the request named, by the IDs it carries.</param>
    /// <param name="words">What local Epic says when the host refuses the read.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <typeparam name="T">The record of the answer.</typeparam>
    /// <returns>The record.</returns>
    /// <exception cref="IndexStorageException">The host gave no usable answer, or one about something else.</exception>
    internal async Task<T> ReadRecordAsync<T>(string path, IReadOnlyList<KeyValuePair<string, string>> query, Func<T, bool> isComplete,
        Func<T, bool> isAsked, IndexApiRefusals words, CancellationToken cancellationToken) where T : class
    {
        HostAnswer answer = await SendAsync(IndexApiCall.Read,
            () => connection.ReadAsync(path, query, Json, MaximumAnswerBytes, cancellationToken)).ConfigureAwait(false);
        T record = Record(answer, IndexApiCall.Read, isComplete, words);
        return isAsked(record)
            ? record
            : throw new IndexStorageException("The host answered with something else than was asked for, so local Epic does not use its answer.",
                AboutSomethingElse());
    }

    /// <summary>
    /// Reads the bytes of one document as they were uploaded.
    /// </summary>
    /// <param name="path">The path of the bytes.</param>
    /// <param name="words">What local Epic says when the host refuses the read.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The bytes, with their line endings and their byte order mark.</returns>
    /// <exception cref="IndexStorageException">The host gave no usable answer, or more bytes than a document can have.</exception>
    internal async Task<byte[]> ReadBytesAsync(string path, IndexApiRefusals words, CancellationToken cancellationToken)
    {
        HostAnswer answer = await SendAsync(IndexApiCall.Read,
            () => connection.ReadAsync(path, OctetStream, (int)MarkdownDocument.MaximumSize, cancellationToken)).ConfigureAwait(false);
        if (answer.Status != Ok)
        {
            throw OwnFailure(answer, IndexApiCall.Read, words);
        }

        return string.Equals(answer.MediaType, OctetStream, StringComparison.OrdinalIgnoreCase)
            ? answer.Body.ToArray()
            : throw Unusable(IndexApiCall.Read, "the bytes of a document");
    }

    /// <summary>
    /// Sends one write under the ID its caller chose and checks that the answer is about that ID.
    /// </summary>
    /// <remarks>
    /// Every doubt about such a write is told in one sentence of <paramref name="words"/>, which names what makes
    /// repeating it safe. An answer about another ID is such a doubt: the host did something, and local Epic cannot tell what.
    /// </remarks>
    /// <param name="path">The path that names the ID.</param>
    /// <param name="body">The values of the write.</param>
    /// <param name="call">The kind of the write, which decides how a refusal is reported.</param>
    /// <param name="isAsked">Tells whether the record is about what the request named, by the IDs it carries.</param>
    /// <param name="words">What local Epic says when the host refuses the write or leaves it in doubt.</param>
    /// <param name="cancellationToken">Cancels the write. A write that already left may still be carried out.</param>
    /// <typeparam name="TBody">The values of the write.</typeparam>
    /// <typeparam name="T">The record of the answer.</typeparam>
    /// <returns>The record.</returns>
    /// <exception cref="IndexCommitUnknownException">The write may have been stored, and no usable answer about it came back.</exception>
    internal async Task<T> PutAsync<TBody, T>(string path, TBody body, IndexApiCall call, Func<T, bool> isAsked, IndexApiRefusals words,
        CancellationToken cancellationToken) where T : class
    {
        byte[] json = JsonSerializer.SerializeToUtf8Bytes(body, s_requests);
        try
        {
            HostAnswer answer = await SendAsync(call,
                () => connection.WriteAsync(HttpMethod.Put, path, json, MaximumAnswerBytes, cancellationToken)).ConfigureAwait(false);
            T record = Record<T>(answer, call, static _ => true, words);
            return isAsked(record) ? record : throw new IndexCommitUnknownException(words.Unconfirmed, AboutSomethingElse());
        }
        catch (IndexCommitUnknownException unknown) when (unknown.Message != words.Unconfirmed)
        {
            throw new IndexCommitUnknownException(words.Unconfirmed, unknown.InnerException ?? unknown);
        }
    }

    private static HostAnswerException AboutSomethingElse() => new("The answer of the host is not about what the request named.");
}
