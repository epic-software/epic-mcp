using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Epic.Index.Domain;
using Epic.Index.Lists;
using Epic.Infra.Hosted.Http;
using Epic.Infra.Hosted.SignIn;

namespace Epic.Index.Data.Remote.Api;

/// <summary>
/// Calls the Index API of the host and turns every outcome into a result or an exception of <c>Epic.Index</c>.
/// </summary>
/// <remarks>
/// An answer of the host is untrusted input. It is read up to a size limit, must have the expected media type and
/// form, and a message it carries is shortened and stripped of control characters before a person or a model sees it.
/// </remarks>
/// <param name="connection">The connection to the host.</param>
/// <param name="pageBytes">The largest page of a list to ask the host for, in bytes.</param>
/// <param name="clock">Measures the time of a list read and how long an answer about the contract is kept.</param>
internal sealed partial class IndexApi(HostConnection connection, int pageBytes, TimeProvider clock)
{
    // The largest document plus room for a byte order mark. A list arrives in pages, each asked for below this.
    private const int MaximumAnswerBytes = (int)MarkdownDocument.MaximumSize + 1024;
    private const int MaximumMessageLength = 300;

    /// <summary>
    /// The largest page of a list that local Epic asks a host for, in bytes: less than half of what it reads of one
    /// answer, so a page that is larger by one entry of the longest size is still read.
    /// </summary>
    internal const int PageBytes = 4 * Mebibyte;

    /// <summary>
    /// The most that local Epic reads of the pages of one list together, in bytes.
    /// </summary>
    internal const long MaximumListBytes = 100L * Mebibyte;

    /// <summary>
    /// The most pages of one list that local Epic follows. A host with pages of 4 MiB needs 25 for the largest list.
    /// </summary>
    internal const int MaximumListPages = 1000;

    /// <summary>
    /// The longest that local Epic reads the pages of one list, from the first request to the last answer.
    /// </summary>
    /// <remarks>
    /// Each request has the time limit of the connection. Without a limit of its own, a list in many slow pages
    /// would be read for as long as its caller waits.
    /// </remarks>
    internal static readonly TimeSpan MaximumListTime = TimeSpan.FromMinutes(5);

    /// <summary>
    /// The most memory that the texts take which local Epic keeps to ask a host whether they changed, in bytes.
    /// </summary>
    internal const long MaximumKeptTextBytes = 32L * Mebibyte;

    private const int Mebibyte = 1024 * 1024;
    private const int MaximumCursorLength = 256;
    private const string MaxBytesParameter = "maxBytes";
    private const string AfterParameter = "after";

    private const int Ok = 200;
    private const int NotModified = 304;
    private const string Json = "application/json";
    private const string Markdown = "text/markdown";

    private static readonly UTF8Encoding s_utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private static readonly JsonSerializerOptions s_requests = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    // A member the host adds is ignored, so a host can grow its answers. A member that is missing or null where the
    // record needs a value makes the answer unusable.
    private static readonly JsonSerializerOptions s_answers = new(JsonSerializerDefaults.Web)
    {
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true
    };

    private static readonly JsonSerializerOptions s_failures = new(JsonSerializerDefaults.Web);

    private readonly string _pageBytes = pageBytes.ToString(CultureInfo.InvariantCulture);
    private readonly KeptTexts _texts = new(MaximumKeptTextBytes);

    /// <summary>
    /// Reads a whole list, page after page, until a page names no next one.
    /// </summary>
    /// <remarks>
    /// Every page is one answer of the host and is untrusted like any other. A host that does not end its list is
    /// not read without end: a page must hold an entry to name a next page, its cursor must be one that local Epic
    /// sends back and that no earlier page of this read named, the pages together stay within
    /// <see cref="MaximumListBytes"/>, and there are at most <see cref="MaximumListPages"/> of them. The bytes count
    /// the answers that are used: an answer that is given up before the one repeat of a read is not counted, so what
    /// a host can make local Epic receive for one list is bounded by the number of pages and not by that sum. The
    /// pages together get <see cref="MaximumListTime"/>: when it has passed, a request that is under way is given up
    /// and no further page is asked for.
    /// </remarks>
    /// <param name="path">The path of the list.</param>
    /// <param name="isComplete">Tells whether a page holds every value its record needs.</param>
    /// <param name="describe">Gives the number of entries of a page and the cursor it names.</param>
    /// <param name="progress">Is told after every page how far the read has come, or <see langword="null"/> when nobody follows it.</param>
    /// <param name="words">
    /// What local Epic says when the host refuses the list, for a list beyond the first slice, or <see langword="null"/>
    /// for a list of the first slice.
    /// </param>
    /// <param name="cancellationToken">Cancels the read between and during the pages.</param>
    /// <returns>The pages, in the order the host gave them.</returns>
    internal async Task<IReadOnlyList<TPage>> ReadListAsync<TPage>(string path, Func<TPage, bool> isComplete, Func<TPage, IndexApiPage> describe,
        IProgress<IndexListProgress>? progress, IndexApiRefusals? words, CancellationToken cancellationToken) where TPage : class
    {
        List<TPage> pages = [];
        HashSet<string> named = new(StringComparer.Ordinal);
        long read = 0;
        int listed = 0;
        string? after = null;
        using var limit = new CancellationTokenSource(MaximumListTime, clock);
        using var withinLimit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, limit.Token);
        do
        {
            if (limit.IsCancellationRequested)
            {
                throw TookTooLong();
            }

            if (pages.Count == MaximumListPages)
            {
                throw new IndexStorageException(
                    $"The host holds a list in more pages than local Epic follows: more than {MaximumListPages} pages.",
                    new HostAnswerException("The pages of one list are more than local Epic follows."));
            }

            KeyValuePair<string, string>[] query = after is null
                ? [new(MaxBytesParameter, _pageBytes)]
                : [new(MaxBytesParameter, _pageBytes), new(AfterParameter, after)];
            HostAnswer answer;
            try
            {
                answer = await SendAsync(IndexApiCall.Read,
                    () => connection.ReadAsync(path, query, Json, MaximumAnswerBytes, withinLimit.Token)).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // The caller sees its own token and not the one that also carries the time limit.
                throw new OperationCanceledException(cancellationToken);
            }
            catch (OperationCanceledException) when (limit.IsCancellationRequested)
            {
                throw TookTooLong();
            }

            read += answer.Body.Length;
            if (read > MaximumListBytes)
            {
                throw new IndexStorageException(
                    $"The host holds a list that is larger than local Epic reads: its pages are above {MaximumListBytes / Mebibyte} MiB together.",
                    new HostAnswerException("The pages of one list are above the limit of local Epic."));
            }

            TPage page = Record(answer, IndexApiCall.Read, isComplete, words);
            (int entries, after) = describe(page);
            if (after is not null && (entries == 0 || after.Length is 0 or > MaximumCursorLength || !named.Add(after)))
            {
                throw Unusable(IndexApiCall.Read, "a page that can be followed");
            }

            pages.Add(page);
            listed += entries;
            progress?.Report(new(pages.Count, listed));
        }
        while (after is not null);

        return pages;
    }

    private static IndexStorageException TookTooLong() => new(
        $"The host took longer than {MaximumListTime.TotalMinutes:0} minutes to give this list, so local Epic stopped reading it. Try again later.",
        new HostAnswerException("The pages of one list took longer than local Epic reads a list."));

    /// <summary>
    /// Reads the whole text of one document.
    /// </summary>
    /// <remarks>
    /// A text that the host gave with a strong entity tag is kept in <see cref="KeptTexts"/>. The next read of the
    /// same path names that tag, and a host that still has the text answers 304 without sending it again. A host that
    /// gives no tag is asked for the whole text every time.
    /// </remarks>
    /// <param name="path">The path of the text.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <param name="words">
    /// What local Epic says when the host refuses the read, for a text beyond the first slice, or <see langword="null"/>
    /// for a document of the first slice.
    /// </param>
    /// <returns>The text, without a byte order mark.</returns>
    internal async Task<string> ReadTextAsync(string path, CancellationToken cancellationToken, IndexApiRefusals? words = null)
    {
        KeptText? held = _texts.Find(path);
        HostAnswer answer = await SendAsync(IndexApiCall.Read,
            () => connection.ReadAsync(path, Markdown, held?.EntityTag, MaximumAnswerBytes, cancellationToken)).ConfigureAwait(false);
        if (held is not null && answer.Status == NotModified)
        {
            return held.Text;
        }

        if (answer.Status != Ok)
        {
            throw words is null ? Failure(answer, IndexApiCall.Read) : OwnFailure(answer, IndexApiCall.Read, words);
        }

        if (!string.Equals(answer.MediaType, Markdown, StringComparison.OrdinalIgnoreCase))
        {
            throw Unusable(IndexApiCall.Read, "Markdown text");
        }

        try
        {
            ReadOnlySpan<byte> bytes = answer.Body.Span;
            string text = s_utf8.GetString(bytes.StartsWith(Encoding.UTF8.Preamble) ? bytes[Encoding.UTF8.Preamble.Length..] : bytes);
            _texts.Keep(path, answer.EntityTag, text);
            return text;
        }
        catch (DecoderFallbackException)
        {
            throw Unusable(IndexApiCall.Read, "Markdown text");
        }
    }

    /// <summary>
    /// Sends one write and reads the record it answers with.
    /// </summary>
    internal async Task<T> WriteAsync<TBody, T>(HttpMethod method, string path, TBody body, IndexApiCall call, Func<T, bool> isComplete,
        CancellationToken cancellationToken) where T : class
    {
        byte[] json = JsonSerializer.SerializeToUtf8Bytes(body, s_requests);
        HostAnswer answer = await SendAsync(call, () => connection.WriteAsync(method, path, json, MaximumAnswerBytes, cancellationToken))
            .ConfigureAwait(false);
        return Record(answer, call, isComplete);
    }

    private static async Task<HostAnswer> SendAsync(IndexApiCall call, Func<Task<HostAnswer>> send)
    {
        try
        {
            return await send().ConfigureAwait(false);
        }
        catch (HostSignInRequiredException signIn)
        {
            throw new IndexAccessDeniedException(signIn.Message, signIn);
        }
        catch (HostUnavailableException unavailable) when (call != IndexApiCall.Read && unavailable.RequestMayHaveArrived)
        {
            throw new IndexCommitUnknownException(
                "The host did not confirm this write, so local Epic does not know whether it was stored. Check on the host, or repeat an upload with the same upload ID.",
                unavailable);
        }
        catch (HostUnavailableException unavailable) when (unavailable.Reason == HostUnavailableReason.KeptSignInUnavailable)
        {
            // The cause is on this PC and not at the host, so the person does not look for it there.
            throw new IndexStorageException(
                "The sign-in kept on this PC could not be read or changed now, often because another program has its file open, so nothing "
                + "was sent to the host. Try again in a moment.",
                unavailable);
        }
        catch (HostUnavailableException unavailable)
        {
            throw new IndexStorageException(
                "The host could not be used, so nothing was read or stored. In connected mode the Index data is kept on the host and local Epic holds no copy.",
                unavailable);
        }
    }

    private static T Record<T>(HostAnswer answer, IndexApiCall call, Func<T, bool> isComplete, IndexApiRefusals? words = null) where T : class
    {
        if (answer.Status != Ok)
        {
            throw words is null ? Failure(answer, call) : OwnFailure(answer, call, words);
        }

        T? record = null;
        if (string.Equals(answer.MediaType, Json, StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                record = JsonSerializer.Deserialize<T>(answer.Body.Span, s_answers);
            }
            catch (JsonException)
            {
                // The text of this exception can quote the answer, so it goes no further.
            }
        }

        return record is not null && isComplete(record) ? record : throw Unusable(call, typeof(T).Name);
    }

    // After a write, an answer that cannot be read does not say that nothing was stored.
    private static IndexStorageException Unusable(IndexApiCall call, string form)
    {
        var cause = new HostAnswerException($"The answer of the host does not have the form of {form}.");
        return call == IndexApiCall.Read
            ? new IndexStorageException("The host gave an answer that local Epic cannot use.", cause)
            : new IndexCommitUnknownException(
                "The host answered this write in a form that local Epic cannot use, so it does not know whether the write was stored.", cause);
    }

    private static Exception Failure(HostAnswer answer, IndexApiCall call)
    {
        HostFailureBody? stated = Stated(answer);
        string? said = Clean(stated?.Message);
        string trace = Clean(stated?.TraceId) is { } id && id.All(static c => char.IsAsciiLetterOrDigit(c) || c == '-')
            ? $" The trace ID of the host is {id}."
            : "";
        var cause = new HostAnswerException($"The host answered with status {answer.Status}.");
        bool upload = call == IndexApiCall.Upload;
        return answer.Status switch
        {
            400 => new IndexRuleException(said ?? "The host refused the values of this operation.", null, cause),
            413 => new IndexRuleException("The host refused this request as too large.", null, cause),
            403 => new IndexAccessDeniedException(
                said is null ? "The host refused this operation for the signed-in person." : $"The host refused this operation: {said}", cause),
            // An upload that the host refused says itself whether anything of it was stored. Local Epic passes that on and
            // does not derive it from the status.
            404 when upload && stated?.WriteOutcome == "NotCommitted" =>
                new UploadDestinationNotFoundException(said ?? "The host does not have this index or folder."),
            404 => new IndexNotFoundException(said ?? "The host does not have what this operation names."),
            409 when upload && stated?.WriteOutcome == "NotCommitted" =>
                new UploadConflictException(said ?? "The host already has another upload with this ID or file name."),
            409 => new IndexConflictException(said ?? "The host already has an entry with this key or name."),
            // A success status other than the one the contract names: the host did something, and local Epic cannot tell what.
            >= 200 and < 300 when call != IndexApiCall.Read => new IndexCommitUnknownException(
                "The host answered this write in a form that local Epic cannot use, so it does not know whether the write was stored.", cause),
            >= 500 when call != IndexApiCall.Read && stated?.WriteOutcome is not ("Rejected" or "NotCommitted") =>
                new IndexCommitUnknownException(
                    (said ?? "The host failed while it handled this write, so local Epic does not know whether it was stored.") + trace, cause),
            429 => Throttled(answer, cause),
            503 => new IndexStorageException((said ?? "The host cannot use its storage now.") + trace, cause),
            _ => new IndexStorageException($"The host answered with status {answer.Status}, which local Epic cannot use." + trace, cause)
        };
    }

    private static HostFailureBody? Stated(HostAnswer answer)
    {
        if (answer.Body.IsEmpty || !string.Equals(answer.MediaType, Json, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<HostFailureBody>(answer.Body.Span, s_failures);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // A message of the host is shown to a person and read by a model. It stays one short line.
    private static string? Clean(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        string line = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        line = string.Concat(line.Where(static c => !char.IsControl(c)));
        return line.Length <= MaximumMessageLength ? line : string.Concat(line.AsSpan(0, MaximumMessageLength - 3), "...");
    }
}
