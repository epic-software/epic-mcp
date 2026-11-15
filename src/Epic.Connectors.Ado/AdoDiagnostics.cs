using System.Diagnostics;
using System.Net;
using Epic.Reviews.Contracts.PullRequests;

namespace Epic.Connectors.Ado;

/// <summary>
/// Names the activity source that reports each Azure DevOps pull request operation.
/// </summary>
/// <remarks>
/// A failure leaves the connector without its cause, so that no provider text can reach a log or an error
/// report. A listener of this source still sees which operation failed, the failure kind, the status code and
/// the type of the cause, and never its message.
/// </remarks>
public static class AdoDiagnostics
{
    /// <summary>
    /// The name of the activity source. One activity is reported for every query and every comment operation.
    /// </summary>
    public const string ActivitySourceName = "Epic.Connectors.Ado";

    private static readonly ActivitySource s_source = new(ActivitySourceName);

    /// <summary>
    /// Returns nothing when no listener asked for this source, which makes every later call free.
    /// </summary>
    internal static Activity? Start(string operation, bool isWrite)
    {
        Activity? activity = s_source.StartActivity(operation, ActivityKind.Client);
        activity?.SetTag("epic.operation", operation);
        activity?.SetTag("epic.write", isWrite);
        return activity;
    }

    internal static void RecordFailure(
        Activity? activity,
        PullRequestFailureKind kind,
        Exception? cause = null,
        HttpStatusCode? status = null)
    {
        if (activity is null)
        {
            return;
        }

        activity.SetStatus(ActivityStatusCode.Error);
        activity.SetTag("epic.failure.kind", kind.ToString());

        if (cause is not null)
        {
            activity.SetTag("error.type", cause.GetType().FullName);
        }

        if (status is { } code)
        {
            activity.SetTag("http.response.status_code", (int)code);
        }
    }
}
