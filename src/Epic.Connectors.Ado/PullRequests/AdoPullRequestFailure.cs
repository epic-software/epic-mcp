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
    /// Retains the original cause for diagnostics without copying provider text into the public message.
    /// </summary>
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

        if (isWrite && kind is PullRequestFailureKind.Unavailable or PullRequestFailureKind.InvalidResponse)
        {
            message += UncertainWriteMessage;
        }

        return new PullRequestAccessException(message, kind, error);
    }

    /// <summary>
    /// Rejects malformed receipts without suggesting that a dispatched write can safely be replayed.
    /// </summary>
    internal static PullRequestAccessException InvalidResponse(bool isWrite = false) =>
        new("Azure DevOps returned malformed pull request data." + (isWrite ? UncertainWriteMessage : string.Empty),
            PullRequestFailureKind.InvalidResponse);

    private static PullRequestFailureKind ClassifyStatus(HttpStatusCode status) => status switch
    {
        HttpStatusCode.Unauthorized => PullRequestFailureKind.Authentication,
        HttpStatusCode.Forbidden => PullRequestFailureKind.Permission,
        HttpStatusCode.TooManyRequests => PullRequestFailureKind.RateLimit,
        HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity => PullRequestFailureKind.Validation,
        _ => PullRequestFailureKind.Unavailable
    };
}
