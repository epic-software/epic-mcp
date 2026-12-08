using System.Globalization;
using System.Net;
using Epic.Providers.Http;
using Epic.Reviews.Contracts.PullRequests;
using Microsoft.VisualStudio.Services.Common;
using Microsoft.VisualStudio.Services.WebApi;

namespace Epic.Connectors.Ado.Transport;

/// <summary>
/// Keeps recovery kinds and safe messages the same for every operation. No provider text enters a failure.
/// </summary>
/// <remarks>
/// A failure says that a write may have completed in three cases only: no answer came back, Azure DevOps
/// answered with a server error, or its answer cannot be read. Every other failure of a write is a refusal, and a
/// refused write was not applied.
/// </remarks>
internal static class AdoFailure
{
    private const string UncertainWriteMessage = " A dispatched write may have completed. Inspect Azure DevOps before retrying.";
    private const string MalformedMessage = "Azure DevOps returned malformed data.";
    private const string UnsupportedAddressMessage = "Azure DevOps returned an unsupported API address.";
    private const string OversizedMessage = "Azure DevOps returned more data than Epic accepts.";

    /// <summary>
    /// Tells a provider failure from a programming error, so that the latter is never disguised as an outage.
    /// </summary>
    /// <param name="error">The exception an SDK call ended with.</param>
    /// <returns><see langword="true"/> when the exception is one the SDK or its transport reports.</returns>
    internal static bool IsExpected(Exception error) =>
        error is VssServiceException or VssAuthenticationException or VssUnauthorizedException
            or HttpRequestException or OperationCanceledException or TimeoutException or ProviderUnreachableException or AdoResponseFailure
            or AdoAddressFailure or ProviderResponseTooLargeException
            or Newtonsoft.Json.JsonException or System.Text.Json.JsonException;

    /// <summary>
    /// Reads the status code a provider failure carries.
    /// </summary>
    /// <returns>The status code, or <see langword="null"/> when no answer came back.</returns>
    internal static HttpStatusCode? ReadStatus(Exception error) => error switch
    {
        AdoResponseFailure response => response.Status,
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
    /// <param name="error">The provider failure.</param>
    /// <param name="writeStarted">
    /// Whether the write of the operation was started. A read, and the reads that come before a write, pass
    /// <see langword="false"/>.
    /// </param>
    internal static PullRequestAccessException Translate(Exception error, bool writeStarted)
    {
        PullRequestFailureKind kind = error switch
        {
            AdoResponseFailure response => ClassifyStatus(response.Status),
            VssServiceResponseException response => ClassifyStatus(response.HttpStatusCode),
            HttpRequestException { StatusCode: { } status } => ClassifyStatus(status),
            VssAuthenticationException or VssUnauthorizedException => PullRequestFailureKind.Authentication,
            Newtonsoft.Json.JsonException or System.Text.Json.JsonException => PullRequestFailureKind.InvalidResponse,
            AdoAddressFailure or ProviderResponseTooLargeException => PullRequestFailureKind.InvalidResponse,
            _ => PullRequestFailureKind.Unavailable
        };

        string message = (error, kind) switch
        {
            (AdoAddressFailure, _) => UnsupportedAddressMessage,
            (ProviderResponseTooLargeException, _) => OversizedMessage,
            (_, PullRequestFailureKind.Authentication) => "Azure DevOps rejected the configured credentials.",
            (_, PullRequestFailureKind.Permission) => "The Azure DevOps token lacks permission for this operation.",
            (_, PullRequestFailureKind.RateLimit) => "Azure DevOps rate limited this operation.",
            (_, PullRequestFailureKind.Validation) => "Azure DevOps rejected the operation's arguments or source location.",
            (_, PullRequestFailureKind.InvalidResponse) => MalformedMessage,
            _ => "Could not communicate with Azure DevOps. Check the organization and the access of the token."
        };

        if (error is AdoResponseFailure { RetryAfter: { } wait })
        {
            message += $" Wait {Math.Ceiling(wait.TotalSeconds).ToString(CultureInfo.InvariantCulture)} seconds before retrying.";
        }
        else if (kind == PullRequestFailureKind.RateLimit)
        {
            message += " Wait before retrying.";
        }

        bool mayHaveCompleted = writeStarted && LeavesWriteInDoubt(kind, ReadStatus(error));

        return new PullRequestAccessException(mayHaveCompleted ? message + UncertainWriteMessage : message, kind)
        {
            WriteMayHaveCompleted = mayHaveCompleted
        };
    }

    /// <summary>
    /// Reports an answer that cannot be used, for a read and for the reads that come before a write.
    /// </summary>
    internal static PullRequestAccessException InvalidResponse() =>
        new(MalformedMessage, PullRequestFailureKind.InvalidResponse);

    /// <summary>
    /// Reports the answer to a write that cannot be used. The write arrived, so it may have completed.
    /// </summary>
    internal static PullRequestAccessException UnreadableReceipt() =>
        new(MalformedMessage + UncertainWriteMessage, PullRequestFailureKind.InvalidResponse)
        {
            WriteMayHaveCompleted = true
        };

    /// <summary>
    /// Reports that no token is configured, in the words of the host that knows where its token comes from.
    /// </summary>
    internal static PullRequestAccessException MissingToken(string instruction) =>
        new(instruction, PullRequestFailureKind.MissingCredentials);

    /// <summary>
    /// Reports an operation that needs the organization from Settings while none is chosen.
    /// </summary>
    internal static PullRequestAccessException MissingOrganization() =>
        new("Choose an Azure DevOps organization in Settings first.");

    /// <summary>
    /// Reports an organization in Settings that is no Azure DevOps Services address.
    /// </summary>
    internal static PullRequestAccessException UntrustedOrganization() =>
        new("The organization in Settings is not an Azure DevOps Services URL.", PullRequestFailureKind.Validation);

    /// <summary>
    /// Reports an origin that names no repository on Azure DevOps Services.
    /// </summary>
    internal static PullRequestAccessException UnsupportedOrigin() =>
        new("This checkout needs an Azure DevOps origin remote.", PullRequestFailureKind.Validation);

    /// <summary>
    /// A write is in doubt when no usable answer came back: nothing at all, a server error or a malformed
    /// answer. A refusal such as "not found" says that the write was not applied.
    /// </summary>
    /// <remarks>
    /// This holds for a write that was started. The reads that come before it never leave a write in doubt,
    /// and <see cref="AdoSession"/> tells the two apart.
    /// </remarks>
    private static bool LeavesWriteInDoubt(PullRequestFailureKind kind, HttpStatusCode? status) => kind switch
    {
        PullRequestFailureKind.InvalidResponse => true,
        PullRequestFailureKind.Unavailable => status is null || (int)status >= 500,
        _ => false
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

/// <summary>
/// Carries the status and wait of one failed response across SDK and raw read boundaries.
/// </summary>
internal sealed class AdoResponseFailure(HttpStatusCode status, TimeSpan? retryAfter)
    : Exception("Azure DevOps returned an unsuccessful response.")
{
    /// <summary>
    /// Keeps the status separate from any provider-controlled error text.
    /// </summary>
    internal HttpStatusCode Status { get; } = status;

    /// <summary>
    /// Keeps a provider wait with the specific response that advertised it.
    /// </summary>
    internal TimeSpan? RetryAfter { get; } = retryAfter;
}

/// <summary>
/// Reports that the SDK was about to send a request to an address outside the admitted organization.
/// </summary>
/// <remarks>
/// The SDK takes its addresses from the resource locations that Azure DevOps reports, so this is an answer of
/// the provider that cannot be followed and no defect of the caller. Nothing was sent to the refused address.
/// The message names no address, because the address is provider data.
/// </remarks>
internal sealed class AdoAddressFailure() : Exception("Azure DevOps directed a request outside the admitted organization.");
