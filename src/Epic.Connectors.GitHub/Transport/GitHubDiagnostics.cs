using System.Diagnostics;
using System.Net;
using Epic.Diagnostics;
using Epic.Providers.Http;
using Epic.Reviews.Contracts.PullRequests;

namespace Epic.Connectors.GitHub.Transport;

/// <summary>
/// Reports each operation to listeners of one activity source: method, route template, status code and how it
/// failed. It never reports an address, a body or a credential.
/// </summary>
/// <remarks>
/// Failures leave the connector without their cause, so that no provider text can escape. This is where the
/// cause stays visible: the type of the exception and what stopped the request, never a message.
/// </remarks>
internal static class GitHubDiagnostics
{
    internal const string SourceName = "Epic.Connectors.GitHub";

    private static readonly ActivitySource s_source = new(SourceName);

    /// <summary>
    /// Returns nothing when no listener asked for this source, which makes every later call free.
    /// </summary>
    internal static Activity? Start(GitHubRequest request)
    {
        Activity? activity = s_source.StartActivity(request.Method.Method + " " + request.Route.Template, ActivityKind.Client);
        activity?.SetTag("http.request.method", request.Method.Method);
        activity?.SetTag("http.route", request.Route.Template);
        return activity;
    }

    internal static void RecordResponse(Activity? activity, HttpStatusCode status) =>
        activity?.SetTag(OperationFailure.Status, (int)status);

    /// <summary>
    /// Marks the activity as failed with what may be known about the failure.
    /// </summary>
    /// <param name="activity">The activity of the request, or <see langword="null"/> when nobody listens.</param>
    /// <param name="kind">The recovery kind of the failure.</param>
    /// <param name="cause">The exception, of which only the type is reported.</param>
    /// <param name="transportCause">What stopped the request, when it never got a usable answer.</param>
    internal static void RecordFailure(Activity? activity, PullRequestFailureKind kind, Exception? cause = null,
        ProviderFailureCause? transportCause = null)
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
        }

        if (transportCause is { } stopped)
        {
            activity.SetTag("epic.failure.cause", stopped.ToString());
        }
    }
}
