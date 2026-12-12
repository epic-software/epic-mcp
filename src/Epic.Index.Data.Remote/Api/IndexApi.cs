using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Epic.Index.Domain;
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
internal sealed class IndexApi(HostConnection connection)
{
    // The largest document plus room for a byte order mark; lists of metadata stay far below it.
    private const int MaximumAnswerBytes = (int)MarkdownDocument.MaximumSize + 1024;
    private const int MaximumMessageLength = 300;
    private const int Ok = 200;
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

    /// <summary>
    /// Reads one record.
    /// </summary>
    internal async Task<T> ReadAsync<T>(string path, Func<T, bool> isComplete, CancellationToken cancellationToken) where T : class
    {
        HostAnswer answer = await SendAsync(IndexApiCall.Read, () => connection.ReadAsync(path, Json, MaximumAnswerBytes, cancellationToken))
            .ConfigureAwait(false);
        return Record(answer, IndexApiCall.Read, isComplete);
    }

    /// <summary>
    /// Reads the whole text of one document.
    /// </summary>
    internal async Task<string> ReadTextAsync(string path, CancellationToken cancellationToken)
    {
        HostAnswer answer = await SendAsync(IndexApiCall.Read, () => connection.ReadAsync(path, Markdown, MaximumAnswerBytes, cancellationToken))
            .ConfigureAwait(false);
        if (answer.Status != Ok)
        {
            throw Failure(answer, IndexApiCall.Read);
        }

        if (!string.Equals(answer.MediaType, Markdown, StringComparison.OrdinalIgnoreCase))
        {
            throw Unusable(IndexApiCall.Read, "Markdown text");
        }

        try
        {
            ReadOnlySpan<byte> bytes = answer.Body.Span;
            return s_utf8.GetString(bytes.StartsWith(Encoding.UTF8.Preamble) ? bytes[Encoding.UTF8.Preamble.Length..] : bytes);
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
        catch (HostUnavailableException unavailable)
        {
            throw new IndexStorageException(
                "The host could not be used, so nothing was read or stored. In connected mode the Index data is kept on the host and local Epic holds no copy.",
                unavailable);
        }
    }

    private static T Record<T>(HostAnswer answer, IndexApiCall call, Func<T, bool> isComplete) where T : class
    {
        if (answer.Status != Ok)
        {
            throw Failure(answer, call);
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
            429 => new IndexStorageException("The host is handling too many requests. Try again later.", cause),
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
