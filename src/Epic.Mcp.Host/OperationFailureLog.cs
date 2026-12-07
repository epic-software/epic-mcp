using System.Diagnostics;
using Epic.Diagnostics;

namespace Epic.Mcp.Host;

/// <summary>
/// Turns failed adapter activities into local log lines even when the host has no trace exporter.
/// </summary>
internal sealed partial class OperationFailureLog : IDisposable
{
    private readonly ActivityListener _listener;

    private OperationFailureLog(ILogger logger)
    {
        _listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name.StartsWith("Epic.", StringComparison.Ordinal),
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            SampleUsingParentId = (ref ActivityCreationOptions<string> _) => ActivitySamplingResult.AllData,
            ActivityStopped = activity => Write(logger, activity)
        };
        ActivitySource.AddActivityListener(_listener);
    }

    /// <summary>
    /// Subscribes for the lifetime of the host and uses its logging scopes and settings.
    /// </summary>
    internal static OperationFailureLog Start(ILoggerFactory loggers) => new(loggers.CreateLogger("Epic.Operations"));

    /// <inheritdoc />
    public void Dispose() => _listener.Dispose();

    private static void Write(ILogger logger, Activity activity)
    {
        if (activity.Status != ActivityStatusCode.Error)
        {
            return;
        }

        double durationMs = activity.Duration.TotalMilliseconds;
        if (activity.GetTagItem(OperationFailure.GitCommand) is string command)
        {
            GitFailed(logger, command, durationMs, activity.GetTagItem(OperationFailure.GitReason) as string,
                activity.GetTagItem(OperationFailure.GitExitCode) as int?);
            if (activity.GetCustomProperty(OperationFailure.GitStandardError) is string standardError)
            {
                GitStandardError(logger, command, standardError);
            }

            return;
        }

        OperationFailed(logger, activity.DisplayName, durationMs, activity.GetTagItem(OperationFailure.Kind) as string,
            activity.GetTagItem(OperationFailure.Status) as int?, activity.GetTagItem(OperationFailure.ErrorChain) as string,
            activity.GetTagItem(OperationFailure.RequestError) as string, activity.GetTagItem(OperationFailure.SocketError) as string,
            activity.GetTagItem(OperationFailure.JsonPath) as string);
    }

    [LoggerMessage(EventId = 3201, Level = LogLevel.Warning,
        Message = "{Operation} failed after {DurationMs} ms: {FailureKind}, status {Status}, {ErrorChain}, request error {RequestError}, socket error {SocketError}, JSON path {JsonPath}")]
    private static partial void OperationFailed(ILogger logger, string operation, double durationMs, string? failureKind,
        int? status, string? errorChain, string? requestError, string? socketError, string? jsonPath);

    [LoggerMessage(EventId = 3202, Level = LogLevel.Warning,
        Message = "git {Command} failed after {DurationMs} ms: {Reason}, exit code {ExitCode}")]
    private static partial void GitFailed(ILogger logger, string command, double durationMs, string? reason, int? exitCode);

    [LoggerMessage(EventId = 3203, Level = LogLevel.Debug, Message = "git {Command} wrote: {StandardError}")]
    private static partial void GitStandardError(ILogger logger, string command, string standardError);
}
