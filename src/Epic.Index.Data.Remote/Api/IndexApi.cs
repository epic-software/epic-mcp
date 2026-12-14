using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Epic.Index.Domain;
using Epic.Index.Lists;
using Epic.Infra.Hosted.Addressing;
using Epic.Infra.Hosted.Http;
using Epic.Infra.Hosted.SignIn;

namespace Epic.Index.Data.Remote.Api;

/// <summary>
/// Calls the Index API of the host and turns every outcome into a result or an exception of <c>Epic.Index</c>.
/// </summary>
/// <remarks>
/// <para>
/// An answer of the host is untrusted input. It is read up to a size limit, must have the expected media type and
/// form, and a message it carries is shortened and stripped of control characters before a person or a model sees it.
/// </para>
/// <para>
/// A good answer must also be about what the request named. Each operation says how an answer shows that, and one
/// that names something else is not the result of the operation: a read fails, and a write has an unknown outcome,
/// because the host did something and did not say that it was this.
/// </para>
/// <para>
/// Every answer can repeat the credential it was sent. The message and the trace ID of a failure go on only when they
/// hold nothing of an access token of the call, and the words of local Epic stand in for them otherwise. A good answer
/// that holds a token is not used at all: a read fails, and a write has an unknown outcome. Every call therefore has a
/// connection of its own, over a token source that keeps what it hands out (<see cref="SentTokens"/>).
/// </para>
/// </remarks>
/// <param name="settings">What connects local Epic to the host.</param>
/// <param name="transport">The HTTP client.</param>
/// <param name="tokens">The source of the access token.</param>
/// <param name="pageBytes">The largest page of a list to ask the host for, in bytes.</param>
/// <param name="clock">Measures the time of a list read and how long an answer about the contract is kept.</param>
internal sealed partial class IndexApi(HostSettings settings, HostTransport transport, IHostAccessTokens tokens, int pageBytes, TimeProvider clock)
{
    // The largest document with a little room above it. A list arrives in pages, each asked for below this.
    private const int MaximumAnswerBytes = DossierAnswerBounds.MaximumRecordBytes;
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

    // A request is JSON and nothing else, so only what JSON itself demands is escaped. The default also escapes the plus
    // sign, which base64 is full of, and then the size of a body depends on the content and is larger for nothing.
    private static readonly JsonSerializerOptions s_requests = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    // A member the host adds is ignored, so a host can grow its answers. A member that is missing or null where the
    // record needs a value makes the answer unusable.
    private static readonly JsonSerializerOptions s_answers = new(JsonSerializerDefaults.Web)
    {
        TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { DossierAnswers.RequireReadingGuidance } },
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
    /// <param name="isOfRequest">Tells whether what a complete page holds belongs to what the request named.</param>
    /// <param name="describe">Gives the number of entries of a page and the cursor it names.</param>
    /// <param name="progress">Is told after every page how far the read has come, or <see langword="null"/> when nobody follows it.</param>
    /// <param name="words">
    /// What local Epic says when the host refuses the list, for a list beyond the first slice, or <see langword="null"/>
    /// for a list of the first slice.
    /// </param>
    /// <param name="cancellationToken">Cancels the read between and during the pages.</param>
    /// <returns>The pages, in the order the host gave them.</returns>
    internal async Task<IReadOnlyList<TPage>> ReadListAsync<TPage>(string path, Func<TPage, bool> isComplete, Func<TPage, bool> isOfRequest,
        Func<TPage, IndexApiPage> describe, IProgress<IndexListProgress>? progress, IndexApiRefusals? words, CancellationToken cancellationToken)
        where TPage : class
    {
        (HostConnection connection, SentTokens sent) = Open();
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

            TPage page = Record(answer, IndexApiCall.Read, sent, isComplete, isOfRequest, words);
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
    /// <para>
    /// The body is the text. A file may start with the byte order mark of its encoding, which is not part of its text,
    /// and the host that keeps the file leaves it out: only there is it known whether the first character is a mark or
    /// content. So nothing is removed here. Removing a mark in both places would take a character of the document away.
    /// </para>
    /// <para>
    /// A text that the host gave with a strong entity tag is kept in <see cref="KeptTexts"/>. The next read of the
    /// same path names that tag, and a host that still has the text answers 304 without sending it again. A host that
    /// gives no tag is asked for the whole text every time.
    /// </para>
    /// </remarks>
    /// <param name="path">The path of the text.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <param name="words">
    /// What local Epic says when the host refuses the read, for a text beyond the first slice, or <see langword="null"/>
    /// for a document of the first slice.
    /// </param>
    /// <returns>The text as the host gave it.</returns>
    /// <exception cref="IndexStorageException">The host gave no usable answer, or a longer text than a document can have.</exception>
    internal async Task<string> ReadTextAsync(string path, CancellationToken cancellationToken, IndexApiRefusals? words = null)
    {
        (HostConnection connection, SentTokens sent) = Open();
        KeptText? held = _texts.Find(path);
        HostAnswer answer = await SendAsync(IndexApiCall.Read,
            () => connection.ReadAsync(path, Markdown, held?.EntityTag, (int)MarkdownDocument.MaximumSize, cancellationToken)).ConfigureAwait(false);
        if (held is not null && answer.Status == NotModified)
        {
            if (!string.Equals(answer.EntityTag, held.EntityTag, StringComparison.Ordinal))
            {
                throw Unusable(IndexApiCall.Read, "the strong entity tag of the held text");
            }

            // The text was held against the tokens of the call that read it. This call can have sent a newer one.
            return sent.AreRepeatedIn(held.Text) ? throw Repeated(IndexApiCall.Read) : held.Text;
        }

        if (answer.Status != Ok)
        {
            throw words is null ? Failure(answer, IndexApiCall.Read, sent) : OwnFailure(answer, IndexApiCall.Read, words);
        }

        if (!string.Equals(answer.MediaType, Markdown, StringComparison.OrdinalIgnoreCase))
        {
            throw Unusable(IndexApiCall.Read, "Markdown text");
        }

        string text;
        try
        {
            text = s_utf8.GetString(answer.Body.Span);
        }
        catch (DecoderFallbackException)
        {
            throw Unusable(IndexApiCall.Read, "Markdown text");
        }

        if (sent.AreRepeatedIn(text))
        {
            throw Repeated(IndexApiCall.Read);
        }

        _texts.Keep(path, answer.EntityTag, text);
        return text;
    }

    /// <summary>
    /// Sends one write and reads the record it answers with.
    /// </summary>
    /// <param name="method">The method of the request.</param>
    /// <param name="path">The path of the request.</param>
    /// <param name="body">The values of the write.</param>
    /// <param name="call">The kind of the write.</param>
    /// <param name="isComplete">Tells whether the record holds every value it needs.</param>
    /// <param name="isOfRequest">Tells whether a complete record confirms the write that the request named.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The record that confirms the write.</returns>
    internal async Task<T> WriteAsync<TBody, T>(HttpMethod method, string path, TBody body, IndexApiCall call, Func<T, bool> isComplete,
        Func<T, bool> isOfRequest, CancellationToken cancellationToken) where T : class
    {
        (HostConnection connection, SentTokens sent) = Open();
        byte[] json = JsonSerializer.SerializeToUtf8Bytes(body, s_requests);
        HostAnswer answer = await SendAsync(call, () => connection.WriteAsync(method, path, json, MaximumAnswerBytes, cancellationToken))
            .ConfigureAwait(false);
        return Record(answer, call, sent, isComplete, isOfRequest);
    }

    // The connection of one call. Its token source keeps the tokens it hands out, so the answer can be held against
    // exactly the ones this call sent: the first one, and the one a renewal produced after a refusal.
    private (HostConnection Connection, SentTokens Sent) Open()
    {
        var sent = new SentTokens(tokens);
        return (new(settings, transport, sent), sent);
    }

    private async Task<HostAnswer> SendAsync(IndexApiCall call, Func<Task<HostAnswer>> send)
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
                "The sign-in kept on this PC could not be read or changed now, often because another program has its file open, so this request "
                + "was not sent. Try again in a moment.",
                unavailable)
            { Reason = IndexStorageFailureReason.SignInUnavailable };
        }
        catch (HostUnavailableException unavailable) when (unavailable.Reason == HostUnavailableReason.SignInUnavailable)
        {
            // The server that did not answer is the one that the person signs in at, and not the host. Often that
            // passes. When it does not, a new sign-in is what repairs it, so the person gets the command at once.
            throw new IndexStorageException(
                $"The sign-in for {settings.Address} could not be renewed now, so this request was not sent. Try again in a moment. If this keeps "
                + $"happening, sign in again: run this command in {settings.SignInShell ?? "a terminal"} on this PC: {settings.SignInCommand}",
                unavailable)
            { Reason = IndexStorageFailureReason.SignInUnavailable };
        }
        catch (HostUnavailableException unavailable) when (unavailable.Reason == HostUnavailableReason.SignInChanged)
        {
            throw new IndexStorageException(unavailable.Message, unavailable) { Reason = IndexStorageFailureReason.SignInChanged };
        }
        catch (HostUnavailableException unavailable)
        {
            throw new IndexStorageException(
                "The host could not be used, so nothing was read or stored. An index with a copy on this PC can still be read with storage: local.",
                unavailable)
            { Reason = IndexStorageFailureReason.HostUnreachable };
        }
    }

    private static T Record<T>(HostAnswer answer, IndexApiCall call, SentTokens sent, Func<T, bool> isComplete, Func<T, bool> isOfRequest,
        IndexApiRefusals? words = null) where T : class
    {
        if (answer.Status != Ok)
        {
            throw words is null ? Failure(answer, call, sent) : OwnFailure(answer, call, words);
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

        if (record is null || !isComplete(record))
        {
            throw Unusable(call, typeof(T).Name);
        }

        if (sent.AreRepeatedInJson(answer.Body.Span))
        {
            throw Repeated(call);
        }

        return isOfRequest(record)
            ? record
            : throw Unrelated(call, "The answer of the host is not about what the request named.");
    }

    /// <summary>
    /// Makes the failure for a good answer that does not belong to what the request named.
    /// </summary>
    /// <param name="call">The kind of the call.</param>
    /// <param name="found">What was found, for the log. It holds no text of the answer.</param>
    /// <returns>A failed read, or an unknown outcome after a write.</returns>
    internal static IndexStorageException Unrelated(IndexApiCall call, string found)
    {
        var cause = new HostAnswerException(found);
        return call == IndexApiCall.Read
            ? new IndexStorageException("The host answered about something else than this request named, so local Epic does not use the answer.", cause)
            : new IndexCommitUnknownException(
                "The host confirmed something else than this write, so local Epic does not know whether the write was stored. Check on the host, "
                + "or repeat an upload with the same upload ID.", cause);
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

    // A good answer that holds a token of the call (REQ-C08) goes nowhere: not to the caller, not into the texts that
    // are kept, and not into a copy on this PC. The log names no part of it.
    private static IndexStorageException Repeated(IndexApiCall call)
    {
        var cause = new HostAnswerException("The answer of the host repeated the access token and was left out.");
        return call == IndexApiCall.Read
            ? new IndexStorageException("The answer of the host holds the access token that it was sent, so local Epic does not use the answer.", cause)
            : new IndexCommitUnknownException(
                "The host answered this write in a form that local Epic cannot use, so it does not know whether the write was stored.", cause);
    }

    private static Exception Failure(HostAnswer answer, IndexApiCall call, SentTokens sent)
    {
        HostFailureBody? stated = Stated(answer);
        bool repeated = false;
        string? said = Passed(stated?.Message, sent, ref repeated);
        string trace = Passed(stated?.TraceId, sent, ref repeated) is { } id && id.All(static c => char.IsAsciiLetterOrDigit(c) || c == '-')
            ? $" The trace ID of the host is {id}."
            : "";
        // The log says why the words of the host are missing. It names no part of what was left out.
        var cause = new HostAnswerException(repeated
            ? $"The host answered with status {answer.Status}. Text of the answer repeated the access token and was left out."
            : $"The host answered with status {answer.Status}.");
        var settled = SettledWrite.Of(answer.Status, call, stated?.WriteOutcome);
        return answer.Status switch
        {
            400 => new IndexRuleException(said ?? "The host refused the values of this operation.", null, cause),
            413 => new IndexRuleException("The host refused this request as too large.", null, cause),
            403 => new IndexAccessDeniedException(
                said is null ? "The host refused this operation for the signed-in person." : $"The host refused this operation: {said}", cause),
            // An upload that the host refused says itself whether anything of it was stored. Local Epic passes that on and
            // does not derive it from the status.
            404 when settled.IsNotCommitted =>
                new UploadDestinationNotFoundException(said ?? "The host does not have this index or folder."),
            404 => new IndexNotFoundException(said ?? "The host does not have what this operation names."),
            409 when settled.IsNotCommitted =>
                new UploadConflictException(said ?? "The host already has another upload with this ID or file name."),
            409 => new IndexConflictException(said ?? "The host already has an entry with this key or name."),
            < 500 when settled.IsUnknown => new IndexCommitUnknownException(
                "The host answered this write in a form that local Epic cannot use, so it does not know whether the write was stored.", cause),
            _ when settled.IsUnknown => new IndexCommitUnknownException(
                (said ?? "The host failed while it handled this write, so local Epic does not know whether it was stored.") + trace, cause),
            429 => Throttled(answer, cause, settled),
            503 => new IndexStorageException((said ?? "The host cannot use its storage now.") + trace, cause) { WriteOutcome = settled.Outcome },
            _ => new IndexStorageException($"The host answered with status {answer.Status}, which local Epic cannot use." + trace, cause)
            {
                WriteOutcome = settled.Outcome
            }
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

    // A text of the host is shown to a person, read by a model and logged. It stays one short line, and it goes on
    // only when it holds nothing of an access token that this call sent (REQ-C08). The line is held against the
    // tokens after the control characters are gone, which could have stood inside a token, and before it is
    // shortened, as far as a run that counts as a token reaches past the cut: a token that the cut ends in is found.
    private static string? Passed(string? text, SentTokens sent, ref bool repeated)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        string line = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        line = string.Concat(line.Where(static c => !char.IsControl(c)));
        if (sent.AppearIn(line.AsSpan(0, Math.Min(line.Length, MaximumMessageLength + SentTokens.TelltaleLength))))
        {
            repeated = true;
            return null;
        }

        return line.Length <= MaximumMessageLength ? line : string.Concat(line.AsSpan(0, MaximumMessageLength - 3), "...");
    }
}
