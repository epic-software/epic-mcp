using Polly;
using Polly.Retry;
using Polly.Timeout;

namespace Epic.Providers.Http;

/// <summary>
/// Owns one primary handler and the only retry and timeout policy for its provider.
/// </summary>
public sealed class ProviderPipeline : DelegatingHandler
{
    private static readonly TimeSpan s_maxRetryAfter = TimeSpan.FromSeconds(5);
    private static readonly ResiliencePropertyKey<ProviderRequest.Attempt> s_attempt = new("Epic.Provider.Attempt");
    private static readonly ResiliencePropertyKey<TimeSpan> s_retryDelay = new("Epic.Provider.RetryDelay");
    private readonly ResiliencePipeline<HttpResponseMessage> _strategy;

    /// <summary>
    /// Builds a pipeline with status and exception information kept inside the provider boundary.
    /// </summary>
    public ProviderPipeline(ProviderEndpoint provider, HttpMessageHandler primary, TimeProvider clock) : base(primary)
    {
        // A standalone Polly builder has no host telemetry listener. Preserve only the explicit safe activity tags.
        _strategy = new ResiliencePipelineBuilder<HttpResponseMessage> { TimeProvider = clock }
            .AddRetry(new RetryStrategyOptions<HttpResponseMessage>
            {
                MaxRetryAttempts = 2,
                ShouldHandle = args => ValueTask.FromResult(ShouldRetry(args.Context, args.Outcome, args.AttemptNumber, provider, clock)),
                DelayGenerator = args => ValueTask.FromResult<TimeSpan?>(
                    args.Context.Properties.GetValue(s_retryDelay, TimeSpan.Zero)),
                OnRetry = args =>
                {
                    if (args.Context.Properties.TryGetValue(s_attempt, out ProviderRequest.Attempt? attempt))
                    {
                        attempt.Activity?.SetTag("http.request.resend_count", args.AttemptNumber + 1);
                    }
                    return default;
                }
            })
            .AddTimeout(TimeSpan.FromSeconds(30))
            .Build();
    }

    /// <inheritdoc />
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        ResilienceContext context = ResilienceContextPool.Shared.Get(continueOnCapturedContext: false, cancellationToken);
        request.Options.TryGetValue(ProviderRequest.Options, out ProviderRequest.Attempt? attempt);
        if (attempt is not null)
        {
            context.Properties.Set(s_attempt, attempt);
        }

        try
        {
            return await _strategy.ExecuteAsync(async context =>
            {
                HttpResponseMessage response = await base.SendAsync(request, context.CancellationToken).ConfigureAwait(false);
                try
                {
                    if (attempt is not null)
                    {
                        attempt.Activity?.SetTag("http.response.status_code", (int)response.StatusCode);
                        await attempt.Consume(response, context.CancellationToken).ConfigureAwait(false);
                    }
                    return response;
                }
                catch
                {
                    response.Dispose();
                    throw;
                }
            }, context).ConfigureAwait(false);
        }
        catch (TimeoutRejectedException)
        {
            throw new ProviderUnreachableException(true);
        }
        finally
        {
            ResilienceContextPool.Shared.Return(context);
        }
    }

    private static bool ShouldRetry(ResilienceContext context, Outcome<HttpResponseMessage> outcome, int attemptNumber,
        ProviderEndpoint provider, TimeProvider clock)
    {
        if (context.CancellationToken.IsCancellationRequested
            || !context.Properties.TryGetValue(s_attempt, out ProviderRequest.Attempt? attempt)
            || !attempt.ReplaySafe)
        {
            return false;
        }

        bool gitHub = provider == ProviderEndpoint.GitHub;
        HttpResponseMessage? response = outcome.Result;
        if (outcome.Exception is not (HttpRequestException { StatusCode: null } or IOException or TimeoutRejectedException)
            && (response is null || !ProviderThrottling.IsTransient(response.StatusCode)
                && !(gitHub && ProviderThrottling.IsGitHubThrottle(response))))
        {
            return false;
        }

        DateTimeOffset now = clock.GetUtcNow();
        TimeSpan? wait = response is null ? null : gitHub
            ? ProviderThrottling.GitHubWait(response, now)
            : ProviderThrottling.RetryAfter(response, now);
        if (wait > s_maxRetryAfter)
        {
            return false;
        }

        double jitter = 0.75 + Random.Shared.NextDouble() * 0.5;
        TimeSpan delay = wait ?? TimeSpan.FromMilliseconds((250 << attemptNumber) * jitter);
        context.Properties.Set(s_retryDelay, delay);
        return delay < attempt.Operation.Remaining;
    }
}
