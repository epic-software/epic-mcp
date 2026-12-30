using System.Diagnostics;
using Epic.Providers.Http;

namespace Epic.Connectors.Ado.Rest.Transport;

/// <summary>
/// Reports each Azure DevOps request to listeners of one activity source: its method, its route template, the
/// status code and how it failed. It never reports an address, a body or a credential.
/// </summary>
/// <remarks>
/// The raw reads and the requests of the SDK transport report here, so a listener of the one source name sees
/// both.
/// </remarks>
internal static class AdoRequestActivity
{
    /// <summary>
    /// The name of the activity source of every Azure DevOps request and operation.
    /// </summary>
    internal const string SourceName = "Epic.Connectors.Ado";

    private static readonly ActivitySource s_source = new(SourceName);

    /// <summary>
    /// Starts the activity of one request.
    /// </summary>
    /// <param name="request">The request, read for its method only.</param>
    /// <param name="routeTemplate">The route without its values.</param>
    /// <returns>The activity, or <see langword="null"/> when no listener asked for this source.</returns>
    internal static Activity? Start(HttpRequestMessage request, string routeTemplate)
    {
        Activity? activity = s_source.StartActivity(request.Method.Method + " " + routeTemplate, ActivityKind.Client);
        activity?.SetTag("http.request.method", request.Method.Method);
        activity?.SetTag("http.route", routeTemplate);
        return activity;
    }

    /// <summary>
    /// Records the status code of an answer.
    /// </summary>
    /// <param name="activity">The activity of the request, or <see langword="null"/> when nobody listens.</param>
    /// <param name="response">The answer of Azure DevOps.</param>
    internal static void RecordResponse(Activity? activity, HttpResponseMessage response) =>
        activity?.SetTag("http.response.status_code", (int)response.StatusCode);

    /// <summary>
    /// Marks the activity as failed with the type of the error and, when known, what stopped the request.
    /// </summary>
    /// <param name="activity">The activity of the request, or <see langword="null"/> when nobody listens.</param>
    /// <param name="error">The error, read for its type only.</param>
    /// <param name="cause">What stopped a request that got no usable answer, or <see langword="null"/>.</param>
    internal static void RecordFailure(Activity? activity, Exception error, ProviderFailureCause? cause = null)
    {
        activity?.SetStatus(ActivityStatusCode.Error);
        activity?.SetTag("error.type", error.GetType().FullName);
        if (cause is { } stopped)
        {
            activity?.SetTag("epic.failure.cause", stopped.ToString());
        }
    }
}
