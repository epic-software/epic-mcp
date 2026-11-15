using System.Net;
using Epic.Reviews.Contracts.PullRequests;
using Microsoft.VisualStudio.Services.Common;
using Microsoft.VisualStudio.Services.WebApi;

namespace Epic.Connectors.Ado.PullRequests;

/// <summary>
/// Keeps recovery decisions and safe public messages consistent across reads and writes.
/// </summary>
internal static class AdoPullRequestFailure
{
    private const string UncertainWriteMessage = " A dispatched write may have completed. Inspect Azure DevOps before retrying.";

    /// <summary>
    /// Leaves programming errors intact instead of disguising them as provider outages.
    /// </summary>
    internal static bool IsExpected(Exception error) =>
        error is VssServiceException or VssAuthenticationException or VssUnauthorizedException
            or HttpRequestException or OperationCanceledException
            or Newtonsoft.Json.JsonException or System.Text.Json.JsonException;

    /// <summary>
    /// Reads the status code a provider failure carries, or nothing when no answer came back.
    /// </summary>
    internal static HttpStatusCode? ReadStatus(Exception error) => error switch
    {
        VssServiceResponseException response => response.HttpStatusCode,
        HttpRequestException { StatusCode: { } status } => status,
        _ => null
    };

    /// <summary>
    /// Describes a provider failure in the connector's own words.
    /// </summary>
    /// <remarks>
    /// The cause is not attached. Its text comes from the provider, and a log or an error report prints the
    /// cause of an exception. <see cref="AdoDiagnostics"/> reports the type of the cause instead.
    /// </remarks>
    internal static PullRequestAccessException Translate(Exception error, bool isWrite)
    {
        PullRequestFailureKind kind = error switch
        {
            VssServiceResponseException response => ClassifyStatus(response.HttpStatusCode),
            HttpRequestException { StatusCode: { } status } => ClassifyStatus(status),
            VssAuthenticationException or VssUnauthorizedException => PullRequestFailureKind.Authentication,
            Newtonsoft.Json.JsonException or System.Text.Json.JsonException => PullRequestFailureKind.InvalidResponse,
            _ => PullRequestFailureKind.Unavailable
        };

        string message = kind switch
        {
            PullRequestFailureKind.Authentication => "Azure DevOps rejected the configured credentials.",
            PullRequestFailureKind.Permission => "The Azure DevOps token lacks permission for this operation.",
            PullRequestFailureKind.RateLimit => "Azure DevOps rate limited this operation. Wait before retrying.",
            PullRequestFailureKind.Validation => "Azure DevOps rejected the operation's arguments or source location.",
            PullRequestFailureKind.InvalidResponse => "Azure DevOps returned malformed pull request data.",
            _ => "Could not communicate with Azure DevOps. Check organization and repository access."
        };

        bool mayHaveCompleted = isWrite && LeavesWriteInDoubt(kind, ReadStatus(error));

        return new PullRequestAccessException(mayHaveCompleted ? message + UncertainWriteMessage : message, kind)
        {
            WriteMayHaveCompleted = mayHaveCompleted
        };
    }

    /// <summary>
    /// A write is in doubt when no usable answer came back: nothing at all, a server error or a malformed
    /// answer. A refusal such as "not found" says that the write was not applied.
    /// </summary>
    /// <remarks>
    /// A write operation reads the pull request before it writes, and a failure does not say which of the two
    /// calls it came from. A read that gets no usable answer therefore counts as a write in doubt: that can
    /// block a repeat that would have been safe, and never allows a second write.
    /// </remarks>
    private static bool LeavesWriteInDoubt(PullRequestFailureKind kind, HttpStatusCode? status) => kind switch
    {
        PullRequestFailureKind.InvalidResponse => true,
        PullRequestFailureKind.Unavailable => status is null || (int)status >= 500,
        _ => false
    };

    /// <summary>
    /// Rejects malformed receipts without suggesting that a dispatched write can safely be replayed.
    /// </summary>
    internal static PullRequestAccessException InvalidResponse(bool isWrite = false) =>
        new("Azure DevOps returned malformed pull request data." + (isWrite ? UncertainWriteMessage : string.Empty),
            PullRequestFailureKind.InvalidResponse)
        {
            WriteMayHaveCompleted = isWrite
        };

    private static PullRequestFailureKind ClassifyStatus(HttpStatusCode status) => status switch
    {
        HttpStatusCode.Unauthorized => PullRequestFailureKind.Authentication,
        HttpStatusCode.Forbidden => PullRequestFailureKind.Permission,
        HttpStatusCode.TooManyRequests => PullRequestFailureKind.RateLimit,
        HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity => PullRequestFailureKind.Validation,
        _ => PullRequestFailureKind.Unavailable
    };
}
