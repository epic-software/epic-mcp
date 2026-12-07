using System.Diagnostics;
using System.Net;
using Epic.Diagnostics;
using Epic.Providers.Http;
using Epic.Reviews.Contracts.PullRequests;
using Newtonsoft.Json;

namespace Epic.Connectors.Ado.Transport;

/// <summary>
/// Reports each operation to listeners of one activity source: its name, whether it writes and how it failed.
/// It never reports an address, a body or a credential.
/// </summary>
/// <remarks>
/// A failure leaves the connector without its cause, so that no provider text can reach a log or an error
/// report. Its status and typed cause remain available on the activity.
/// </remarks>
internal static class AdoDiagnostics
{
    internal const string SourceName = "Epic.Connectors.Ado";

    private static readonly ActivitySource s_source = new(SourceName);

    /// <summary>
    /// Starts the activity of one operation.
    /// </summary>
    /// <returns>
    /// The activity, or <see langword="null"/> when no listener asked for this source, which makes every later
    /// call free.
    /// </returns>
    internal static Activity? Start(AdoOperation operation)
    {
        Activity? activity = s_source.StartActivity(operation.Name, ActivityKind.Client);
        activity?.SetTag("epic.operation", operation.Name);
        activity?.SetTag("epic.write", operation.IsWrite);
        return activity;
    }

    /// <summary>
    /// Marks the activity as failed with what may be known about the failure.
    /// </summary>
    /// <param name="activity">The activity of the operation, or <see langword="null"/> when nobody listens.</param>
    /// <param name="kind">The recovery kind of the failure.</param>
    /// <param name="cause">The provider exception, read for structural details.</param>
    /// <param name="status">The status code the provider answered with, when it answered.</param>
    /// <param name="callerCancelled">
    /// Whether the caller cancelled. A cancelled operation is a failure only when its write was already sent.
    /// </param>
    internal static void RecordFailure(
        Activity? activity,
        PullRequestFailureKind kind,
        Exception? cause = null,
        HttpStatusCode? status = null,
        bool callerCancelled = false)
    {
        if (activity is null)
        {
            return;
        }

        activity.SetStatus(ActivityStatusCode.Error);
        activity.SetTag(OperationFailure.Kind, kind.ToString());

        if (cause is not null)
        {
            OperationFailure.Describe(activity, cause);
            Exception? error = cause;
            for (int depth = 0; error is not null && depth < 5; depth++, error = error.InnerException)
            {
                if (error is JsonReaderException { Path: { } path })
                {
                    activity.SetTag(OperationFailure.JsonPath, OperationFailure.SafeJsonPath(path));
                    break;
                }
            }
        }

        if (ReadTransportCause(cause, callerCancelled) is { } stopped)
        {
            activity.SetTag("epic.failure.cause", stopped.ToString());
        }

        if (status is { } code)
        {
            activity.SetTag(OperationFailure.Status, (int)code);
        }
    }

    // A request without an answer ends an operation in one of three shapes: the failure of the transport, a
    // transport exception of a substituted client, or a cancellation. The cancellation is the caller's when the
    // caller gave up after a write was sent, and the end of the operation's time otherwise. An answered request
    // has no such cause.
    private static ProviderFailureCause? ReadTransportCause(Exception? cause, bool callerCancelled) =>
        cause is ProviderUnreachableException or OperationCanceledException or IOException or HttpRequestException { StatusCode: null }
            ? ProviderUnreachableException.From(cause, requestDispatched: true, callerCancelled).Cause
            : null;
}
