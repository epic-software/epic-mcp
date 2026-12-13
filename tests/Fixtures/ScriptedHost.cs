using System.Net;
using System.Net.Http.Headers;
using System.Text;

namespace Epic.Testing;

/// <summary>
/// Stands in for a host at the HTTP boundary: it answers each request with the next scripted answer and keeps what
/// it was sent.
/// </summary>
internal sealed class ScriptedHost : HttpMessageHandler
{
    private readonly Queue<Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>> _answers = new();

    /// <summary>
    /// Gets the requests in the order they arrived.
    /// </summary>
    internal List<ReceivedRequest> Requests { get; } = [];

    /// <summary>
    /// The headers of every request in the order of <see cref="Requests"/>: each name with its values, joined by a space.
    /// The headers of the body, such as its media type, are not among them.
    /// </summary>
    internal List<IReadOnlyDictionary<string, string>> Headers { get; } = [];

    /// <summary>
    /// Gets the number of scripted answers that no request has taken. A test that scripts a case it means to reach
    /// asserts that none is left.
    /// </summary>
    internal int AnswersLeft => _answers.Count;

    /// <summary>
    /// Scripts an answer with a status and, optionally, a body.
    /// </summary>
    internal ScriptedHost Answer(int status, string? body = null, string contentType = "application/json; charset=utf-8") =>
        Answer((_, _) => Task.FromResult(Response(status, body is null ? null : Encoding.UTF8.GetBytes(body), contentType)));

    /// <summary>
    /// Scripts an answer with a status and the bytes of a body.
    /// </summary>
    internal ScriptedHost Answer(int status, byte[] body, string contentType) =>
        Answer((_, _) => Task.FromResult(Response(status, body, contentType)));

    /// <summary>
    /// Scripts an answer with a status, headers of its own and, optionally, a body.
    /// </summary>
    /// <param name="status">The status of the answer.</param>
    /// <param name="headers">The headers of the answer, each as the host would write its value.</param>
    /// <param name="body">The body, or <see langword="null"/> for an answer without one.</param>
    /// <param name="contentType">The content type of the body.</param>
    internal ScriptedHost Answer(int status, IReadOnlyDictionary<string, string> headers, string? body = null,
        string contentType = "application/json; charset=utf-8") =>
        Answer((_, _) =>
        {
            HttpResponseMessage response = Response(status, body is null ? null : Encoding.UTF8.GetBytes(body), contentType);
            foreach ((string name, string value) in headers)
            {
                response.Headers.TryAddWithoutValidation(name, value);
            }

            return Task.FromResult(response);
        });

    /// <summary>
    /// Scripts a failure of the connection.
    /// </summary>
    internal ScriptedHost Fail(Exception failure) => Answer((_, _) => Task.FromException<HttpResponseMessage>(failure));

    /// <summary>
    /// Scripts an answer that never comes: the request ends when it is cancelled.
    /// </summary>
    internal ScriptedHost NeverAnswer() => Answer(async (_, cancellationToken) =>
    {
        await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        throw new InvalidOperationException("The wait ended without a cancellation.");
    });

    /// <summary>
    /// Scripts an answer that a test computes from the request.
    /// </summary>
    internal ScriptedHost Answer(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> answer)
    {
        _answers.Enqueue(answer);
        return this;
    }

    internal static HttpResponseMessage Response(int status, byte[]? body, string contentType)
    {
        var response = new HttpResponseMessage((HttpStatusCode)status);
        if (body is not null)
        {
            response.Content = new ByteArrayContent(body);
            response.Content.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);
        }

        return response;
    }

    /// <inheritdoc/>
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        string? body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
        Requests.Add(new(request.Method.Method, request.RequestUri!, request.Headers.Authorization?.Scheme,
            request.Headers.Authorization?.Parameter, request.Content?.Headers.ContentType?.ToString(), body,
            string.Join(",", request.Headers.Accept.Select(accept => accept.MediaType))));
        Headers.Add(request.Headers.ToDictionary(header => header.Key, header => string.Join(' ', header.Value), StringComparer.OrdinalIgnoreCase));
        return _answers.Count == 0
            ? throw new InvalidOperationException($"No answer is scripted for request {Requests.Count}.")
            : await _answers.Dequeue()(request, cancellationToken);
    }
}

/// <summary>
/// One request as a host received it.
/// </summary>
internal sealed record ReceivedRequest(string Method, Uri Address, string? Scheme, string? Token, string? ContentType, string? Body, string Accept);
