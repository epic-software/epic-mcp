using System.Diagnostics;
using System.Runtime.ExceptionServices;

namespace Epic.Providers.Http;

/// <summary>
/// Binds a send to the operation, activity, and body reader that own it.
/// </summary>
/// <remarks>
/// Both methods also work over a sender that is no <see cref="ProviderPipeline"/>. The response is then read
/// once, after the send, without retries and without an attempt timeout.
/// </remarks>
public static class ProviderRequest
{
    internal static readonly HttpRequestOptionsKey<Attempt> Options = new("Epic.Provider.Attempt");

    /// <summary>
    /// Consumes the provider response under the attempt deadline and keeps feature error types intact.
    /// </summary>
    /// <typeparam name="TResult">What the reader makes of the response.</typeparam>
    /// <param name="sender">The provider pipeline.</param>
    /// <param name="request">The request. The caller keeps ownership and disposes it.</param>
    /// <param name="operation">The operation whose budget bounds the send, its retries and the read.</param>
    /// <param name="replaySafe">Whether the request may be sent again after a failed attempt.</param>
    /// <param name="activity">The activity that receives the status code and the resend count, or null.</param>
    /// <param name="read">
    /// Reads the response. It runs for every attempt, also one that is sent again. An exception it throws for
    /// an unsuccessful answer is kept and rethrown only when that answer is the final one.
    /// </param>
    /// <param name="cancellationToken">Cancels this request independently of others in the same operation.</param>
    /// <returns>The result of <paramref name="read"/> for the final response. The response is disposed.</returns>
    /// <exception cref="ProviderUnreachableException">An attempt ran out of time.</exception>
    /// <exception cref="HttpRequestException">The last attempt failed in transit.</exception>
    /// <exception cref="OperationCanceledException">The budget of the operation ran out, or its caller cancelled.</exception>
    public static async Task<TResult> ReadAsync<TResult>(HttpMessageInvoker sender, HttpRequestMessage request,
        ProviderOperation operation, bool replaySafe, Activity? activity,
        Func<HttpResponseMessage, CancellationToken, Task<TResult>> read, CancellationToken cancellationToken = default)
    {
        var reader = new ResponseReader<TResult>(read);
        request.Options.Set(Options, new(operation, replaySafe, activity, reader.ConsumeAsync));
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(operation.Token, cancellationToken);
        using HttpResponseMessage response = await sender.SendAsync(request, deadline.Token).ConfigureAwait(false);
        return reader.Consumed ? reader.Result() : await read(response, deadline.Token).ConfigureAwait(false);
    }

    /// <summary>
    /// Supplies the SDK with a response whose body is already inside the completed attempt budget.
    /// </summary>
    /// <remarks>
    /// The body is read into memory before the caller sees the response, so its size is capped. A transient
    /// answer is not read at all, because the pipeline sends its request again or reports its status.
    /// </remarks>
    /// <param name="sender">The provider pipeline.</param>
    /// <param name="request">The request. The caller keeps ownership and disposes it.</param>
    /// <param name="operation">The operation whose budget bounds the send, its retries and the read.</param>
    /// <param name="replaySafe">Whether the request may be sent again after a failed attempt.</param>
    /// <param name="activity">The activity that receives the status code and the resend count, or null.</param>
    /// <param name="responseLimit">The largest body in bytes that is read into memory. Greater than zero.</param>
    /// <param name="cancellationToken">Cancels the send on behalf of the caller.</param>
    /// <returns>The final response with a buffered body. The caller disposes it.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="responseLimit"/> is zero or negative.</exception>
    /// <exception cref="ProviderResponseTooLargeException">
    /// The body is larger than <paramref name="responseLimit"/>. The request is not sent again.
    /// </exception>
    /// <exception cref="ProviderUnreachableException">An attempt ran out of time.</exception>
    /// <exception cref="HttpRequestException">The last attempt failed in transit.</exception>
    /// <exception cref="OperationCanceledException">The caller cancelled, or the budget of the operation ran out.</exception>
    public static async Task<HttpResponseMessage> SendBufferedAsync(HttpMessageInvoker sender, HttpRequestMessage request,
        ProviderOperation operation, bool replaySafe, Activity? activity, long responseLimit, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(responseLimit);
        var buffer = new ResponseBuffer(responseLimit);
        request.Options.Set(Options, new(operation, replaySafe, activity, buffer.ConsumeAsync));
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(operation.Token, cancellationToken);
        HttpResponseMessage response = await sender.SendAsync(request, deadline.Token).ConfigureAwait(false);
        if (buffer.Consumed)
        {
            return response;
        }

        // A sender without the provider pipeline hands back a response nobody read. The cap holds there too.
        try
        {
            await buffer.ConsumeAsync(response, deadline.Token).ConfigureAwait(false);
            return response;
        }
        catch
        {
            response.Dispose();
            throw;
        }
    }

    internal sealed record Attempt(ProviderOperation Operation, bool ReplaySafe, Activity? Activity,
        Func<HttpResponseMessage, CancellationToken, Task> Consume);

    private sealed class ResponseBuffer(long limit)
    {
        internal bool Consumed { get; private set; }

        // The declared length refuses an oversized body before a byte is read. The read is capped as well,
        // because a sender may declare no length or a wrong one.
        internal async Task ConsumeAsync(HttpResponseMessage response, CancellationToken cancellationToken)
        {
            Consumed = true;
            if (ProviderThrottling.IsTransient(response.StatusCode))
            {
                return;
            }

            if (response.Content.Headers.ContentLength > limit)
            {
                throw new ProviderResponseTooLargeException(limit);
            }

            try
            {
                await response.Content.LoadIntoBufferAsync(limit, cancellationToken).ConfigureAwait(false);
            }
            catch (HttpRequestException error) when (error.HttpRequestError == HttpRequestError.ConfigurationLimitExceeded)
            {
                // Without this the pipeline would take the refusal for a transport fault and send the request again.
                throw new ProviderResponseTooLargeException(limit);
            }
        }
    }

    private sealed class ResponseReader<TResult>(Func<HttpResponseMessage, CancellationToken, Task<TResult>> read)
    {
        private TResult? _result;
        private ExceptionDispatchInfo? _failure;

        internal bool Consumed { get; private set; }

        internal async Task ConsumeAsync(HttpResponseMessage response, CancellationToken token)
        {
            Consumed = true;
            _failure = null;
            try
            {
                _result = await read(response, token).ConfigureAwait(false);
            }
            catch (Exception error) when (!response.IsSuccessStatusCode
                && error is not (OperationCanceledException or HttpRequestException or IOException))
            {
                // Keep the response status available to the retry strategy and rethrow its classification
                // only when this response is final. Cancellation and body I/O stay attempt failures.
                _failure = ExceptionDispatchInfo.Capture(error);
            }
        }

        internal TResult Result()
        {
            _failure?.Throw();
            return _result!;
        }
    }
}
