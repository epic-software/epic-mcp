using System.Net.Http.Headers;
using Epic.Infra.Hosted.Addressing;
using Epic.Infra.Hosted.SignIn;

namespace Epic.Infra.Hosted.Http;

/// <summary>
/// Sends requests of local Epic to the configured host as the signed-in person.
/// </summary>
/// <remarks>
/// <para>The access token goes to the configured host and nowhere else: every address comes from
/// <see cref="HostAddress.Resolve"/>, and no redirect is followed. The token appears in no exception of this class.</para>
/// <para>A read is sent once more after a failure that an immediate repeat can cure. A write is never repeated by
/// itself, with one exception: the host carried nothing out for a request that it answered with 401, so after a
/// renewed token that request is sent once more, whether it reads or writes.</para>
/// </remarks>
/// <param name="address">The address of the host.</param>
/// <param name="transport">The HTTP client.</param>
/// <param name="tokens">The source of the access token.</param>
public sealed class HostConnection(HostAddress address, HostTransport transport, IHostAccessTokens tokens)
{
    private const int Unauthorized = 401;

    /// <summary>
    /// Reads a resource of the host.
    /// </summary>
    /// <param name="path">The absolute path, with escaped segments.</param>
    /// <param name="accept">The media type to ask for.</param>
    /// <param name="maximumAnswerBytes">The largest body to accept.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The answer, whatever its status.</returns>
    /// <exception cref="HostSignInRequiredException">There is no sign-in that the host accepts.</exception>
    /// <exception cref="HostUnavailableException">There is no usable answer.</exception>
    public Task<HostAnswer> ReadAsync(string path, string accept, int maximumAnswerBytes, CancellationToken cancellationToken) =>
        SendAsync(new(HttpMethod.Get, address.Resolve(path), accept, null, maximumAnswerBytes), cancellationToken);

    /// <summary>
    /// Sends a write to the host as one JSON object and expects JSON back.
    /// </summary>
    /// <param name="method">POST or PUT.</param>
    /// <param name="path">The absolute path, with escaped segments.</param>
    /// <param name="json">The JSON object, as UTF-8.</param>
    /// <param name="maximumAnswerBytes">The largest body to accept.</param>
    /// <param name="cancellationToken">Cancels the write. A write that already left may still be carried out.</param>
    /// <returns>The answer, whatever its status.</returns>
    /// <exception cref="HostSignInRequiredException">There is no sign-in that the host accepts.</exception>
    /// <exception cref="HostUnavailableException">
    /// There is no usable answer. <see cref="HostUnavailableException.RequestMayHaveArrived"/> tells whether the write
    /// may have been carried out.
    /// </exception>
    public Task<HostAnswer> WriteAsync(HttpMethod method, string path, ReadOnlyMemory<byte> json, int maximumAnswerBytes,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(method);
        if (method != HttpMethod.Post && method != HttpMethod.Put)
        {
            throw new ArgumentException("A write is sent with POST or PUT.", nameof(method));
        }

        return SendAsync(new(method, address.Resolve(path), JsonMediaType, json, maximumAnswerBytes), cancellationToken);
    }

    private const string JsonMediaType = "application/json";

    private async Task<HostAnswer> SendAsync(Exchange exchange, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(exchange.MaximumAnswerBytes);
        string token = await tokens.CurrentAsync(cancellationToken).ConfigureAwait(false) ?? throw new HostSignInRequiredException();
        HostAnswer answer = await SendWithRepeatAsync(exchange, token, cancellationToken).ConfigureAwait(false);
        if (answer.Status != Unauthorized)
        {
            return answer;
        }

        string renewed = await tokens.RenewAsync(token, cancellationToken).ConfigureAwait(false) ?? throw new HostSignInRequiredException();
        answer = await SendWithRepeatAsync(exchange, renewed, cancellationToken).ConfigureAwait(false);
        return answer.Status == Unauthorized ? throw new HostSignInRequiredException() : answer;
    }

    private async Task<HostAnswer> SendWithRepeatAsync(Exchange exchange, string token, CancellationToken cancellationToken)
    {
        if (exchange.Json is not null)
        {
            return await SendOnceAsync(exchange, token, cancellationToken).ConfigureAwait(false);
        }

        try
        {
            HostAnswer answer = await SendOnceAsync(exchange, token, cancellationToken).ConfigureAwait(false);
            if (answer.Status is not (502 or 503 or 504))
            {
                return answer;
            }
        }
        catch (HostUnavailableException failure) when (failure.IsTransient)
        {
            // The repeat below answers for this attempt.
        }

        return await SendOnceAsync(exchange, token, cancellationToken).ConfigureAwait(false);
    }

    private async Task<HostAnswer> SendOnceAsync(Exchange exchange, string token, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(exchange.Method, exchange.Target);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.Accept.Add(new(exchange.Accept));
        if (exchange.Json is { } json)
        {
            request.Content = new ReadOnlyMemoryContent(json) { Headers = { ContentType = new(JsonMediaType) } };
        }

        using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        budget.CancelAfter(transport.RequestBudget);
        try
        {
            using HttpResponseMessage response = await transport.SendAsync(request, budget.Token).ConfigureAwait(false);
            int status = (int)response.StatusCode;
            if (status is >= 300 and < 400 || (response.RequestMessage?.RequestUri ?? exchange.Target) != exchange.Target)
            {
                throw new HostUnavailableException(HostUnavailableReason.Redirected);
            }

            byte[] body = await ReadBodyAsync(response.Content, exchange.MaximumAnswerBytes, budget.Token).ConfigureAwait(false);
            return new(status, response.Content.Headers.ContentType?.MediaType, body);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException(cancellationToken);
        }
        catch (OperationCanceledException timeout)
        {
            throw new HostUnavailableException(HostUnavailableReason.TimedOut, timeout);
        }
        catch (HttpRequestException failure)
        {
            throw new HostUnavailableException(NeverLeft(failure) ? HostUnavailableReason.NoConnection : HostUnavailableReason.NoAnswer, failure);
        }
        catch (IOException failure)
        {
            throw new HostUnavailableException(HostUnavailableReason.NoAnswer, failure);
        }
    }

    private static bool NeverLeft(HttpRequestException failure) => failure.HttpRequestError is HttpRequestError.NameResolutionError
        or HttpRequestError.ConnectionError or HttpRequestError.SecureConnectionError or HttpRequestError.ProxyTunnelError;

    private static async Task<byte[]> ReadBodyAsync(HttpContent content, int maximumBytes, CancellationToken cancellationToken)
    {
        if (content.Headers.ContentLength > maximumBytes)
        {
            throw new HostUnavailableException(HostUnavailableReason.AnswerTooLarge);
        }

        Stream stream = await content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using (stream.ConfigureAwait(false))
        {
            using var body = new MemoryStream();
            byte[] buffer = new byte[81920];
            int read;
            while ((read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) != 0)
            {
                if (body.Length + read > maximumBytes)
                {
                    throw new HostUnavailableException(HostUnavailableReason.AnswerTooLarge);
                }

                body.Write(buffer, 0, read);
            }

            return body.ToArray();
        }
    }

    private sealed record Exchange(HttpMethod Method, Uri Target, string Accept, ReadOnlyMemory<byte>? Json, int MaximumAnswerBytes);
}
