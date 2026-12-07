using System.Diagnostics;
using System.Runtime.ExceptionServices;

namespace Epic.Providers.Http;

/// <summary>
/// Binds a send to the operation, activity, and body reader that own it.
/// </summary>
public static class ProviderRequest
{
    internal static readonly HttpRequestOptionsKey<Attempt> Options = new("Epic.Provider.Attempt");

    /// <summary>
    /// Consumes the provider response under the attempt deadline and keeps feature error types intact.
    /// </summary>
    public static async Task<TResult> ReadAsync<TResult>(HttpMessageInvoker sender, HttpRequestMessage request,
        ProviderOperation operation, bool replaySafe, Activity? activity,
        Func<HttpResponseMessage, CancellationToken, Task<TResult>> read)
    {
        var reader = new ResponseReader<TResult>(read);
        request.Options.Set(Options, new(operation, replaySafe, activity, reader.ConsumeAsync));
        using HttpResponseMessage response = await sender.SendAsync(request, operation.Token).ConfigureAwait(false);
        return reader.Consumed ? reader.Result() : await read(response, operation.Token).ConfigureAwait(false);
    }

    /// <summary>
    /// Supplies the SDK with a response whose body is already inside the completed attempt budget.
    /// </summary>
    public static Task<HttpResponseMessage> SendBufferedAsync(HttpMessageInvoker sender, HttpRequestMessage request,
        ProviderOperation operation, bool replaySafe, Activity? activity, CancellationToken cancellationToken)
    {
        request.Options.Set(Options, new(operation, replaySafe, activity,
            static (response, token) => ProviderThrottling.IsTransient(response.StatusCode)
                ? Task.CompletedTask : response.Content.LoadIntoBufferAsync(token)));
        return sender.SendAsync(request, cancellationToken);
    }

    internal sealed record Attempt(ProviderOperation Operation, bool ReplaySafe, Activity? Activity,
        Func<HttpResponseMessage, CancellationToken, Task> Consume);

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
