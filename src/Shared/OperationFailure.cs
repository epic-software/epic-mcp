using System.Diagnostics;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using System.Text.RegularExpressions;

namespace Epic.Diagnostics;

/// <summary>
/// Shares the failure vocabulary between activity producers and the host without an adapter dependency.
/// </summary>
internal static partial class OperationFailure
{
    internal const string Kind = "epic.failure.kind";
    internal const string ErrorType = "error.type";
    internal const string ErrorChain = "epic.error.chain";
    internal const string RequestError = "epic.error.http_request_error";
    internal const string SocketError = "epic.error.socket_error";
    internal const string JsonPath = "epic.error.json_path";
    internal const string Status = "http.response.status_code";
    internal const string GitCommand = "epic.git.command";
    internal const string GitExitCode = "process.exit.code";
    internal const string GitReason = "epic.git.reason";
    internal const string GitStandardError = "epic.git.stderr";

    /// <summary>
    /// Records the safe HTTP provider failure tags before the producer discards provider content.
    /// </summary>
    internal static void RecordProviderFailure(Activity? activity, string kind, Exception? cause, int? status, string? transportCause)
    {
        if (activity is null)
        {
            return;
        }

        activity.SetStatus(ActivityStatusCode.Error);
        activity.SetTag(Kind, kind);
        if (status.HasValue)
        {
            activity.SetTag(Status, status);
        }

        if (transportCause is not null)
        {
            activity.SetTag("epic.failure.cause", transportCause);
        }

        if (cause is not null)
        {
            Describe(activity, cause);
        }
    }

    /// <summary>
    /// Records typed facts before a producer discards the original exception and its provider text.
    /// </summary>
    internal static void Describe(Activity activity, Exception cause, JsonTypeInfo? jsonType = null)
    {
        activity.SetTag(ErrorType, cause.GetType().FullName);
        var chain = new List<string>(5);
        HttpRequestError? request = null;
        SocketError? socket = null;
        string? path = null;
        for (Exception? error = cause; error is not null && chain.Count < 5; error = error.InnerException)
        {
            chain.Add(error.GetType().FullName ?? error.GetType().Name);
            if (error is HttpRequestException { HttpRequestError: not HttpRequestError.Unknown } http)
            {
                request ??= http.HttpRequestError;
            }

            if (error is SocketException network)
            {
                socket ??= network.SocketErrorCode;
            }

            if (error is JsonException { Path: { } jsonPath })
            {
                path ??= SafeJsonPath(jsonPath, jsonType);
            }
        }

        activity.SetTag(ErrorChain, string.Join(" > ", chain));
        activity.SetTag(RequestError, request?.ToString());
        activity.SetTag(SocketError, socket?.ToString());
        activity.SetTag(JsonPath, path);
    }

    /// <summary>
    /// Keeps array indices and contract-owned names because a parser path can contain provider-controlled keys.
    /// </summary>
    internal static string SafeJsonPath(string path, JsonTypeInfo? type = null)
    {
        const int maximumPathLength = 256;
        var safe = new StringBuilder("$");
        string segments = path.StartsWith('$', StringComparison.Ordinal) ? path[1..] : "." + path;
        for (Match part = PathPart().Match(segments); part.Success && safe.Length < maximumPathLength; part = part.NextMatch())
        {
            if (part.Groups[1].Success)
            {
                safe.Append(part.Value);
                type = NestedType(type, type?.ElementType);
                continue;
            }

            if (!part.Groups[2].Success)
            {
                // A quoted key or an unfamiliar path syntax can contain arbitrary input.
                safe.Append(".*");
                break;
            }

            string name = part.Groups[2].Value;
            JsonPropertyInfo? property = type?.Properties.FirstOrDefault(candidate => candidate.Name == name);
            safe.Append('.').Append(property?.Name ?? "*");
            type = NestedType(type, property?.PropertyType);
        }

        return safe.Length > maximumPathLength ? safe.ToString(0, maximumPathLength) : safe.ToString();
    }

    private static JsonTypeInfo? NestedType(JsonTypeInfo? parent, Type? type) =>
        type is not null && parent!.Options.TryGetTypeInfo(type, out JsonTypeInfo? nested) ? nested : null;

    [GeneratedRegex(@"\G(?:\[([0-9]{1,10})\]|\.([A-Za-z0-9_-]{1,128})|.)", RegexOptions.CultureInvariant | RegexOptions.Singleline)]
    private static partial Regex PathPart();
}
