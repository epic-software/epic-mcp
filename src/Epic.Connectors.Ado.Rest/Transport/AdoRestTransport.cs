using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Epic.Connectors.Ado.Rest.Addresses;
using Epic.Providers.Http;
using Epic.Workspace.Contracts;

namespace Epic.Connectors.Ado.Rest.Transport;

/// <summary>
/// Sends the plain REST reads of Azure DevOps through one provider pipeline, without the Azure DevOps SDK.
/// </summary>
/// <remarks>
/// <para>
/// A request leaves only for an address of the admitted organization and only with a credential that was
/// issued for Azure DevOps under the grant of the request.
/// </para>
/// <para>
/// An instance holds no mutable state, is shared by all operations of the host and is safe to use from any
/// thread. A host that also uses the SDK connector builds its SDK transport on this instance, so both send
/// through one pipeline and measure with one clock. Dispose the transport once, after the last operation ended.
/// </para>
/// </remarks>
public sealed class AdoRestTransport : IDisposable
{
    /// <summary>
    /// The name of the activity source that reports each Azure DevOps request: its method, its route template,
    /// the status code and how it failed. It never reports an address, a body or a credential.
    /// </summary>
    public const string ActivitySourceName = AdoRequestActivity.SourceName;

    /// <summary>
    /// Names Azure DevOps the way a credential names its provider.
    /// </summary>
    internal const string CredentialProvider = "AzureDevOps";

    /// <summary>
    /// Builds the transport on a pipeline that it borrows. Whoever composes the transport owns the pipeline and
    /// disposes it, after the transport.
    /// </summary>
    /// <param name="pipeline">
    /// The Azure DevOps provider pipeline: a <see cref="ProviderPipeline"/> for
    /// <see cref="ProviderEndpoint.AzureDevOps"/> over the handler of <see cref="CreatePrimaryHandler"/>. The
    /// pipeline sends a failed read again and bounds each attempt.
    /// </param>
    /// <param name="clock">Measures operation budgets and interprets the date form of a provider wait.</param>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="pipeline"/> or <paramref name="clock"/> is <see langword="null"/>.
    /// </exception>
    public AdoRestTransport(HttpMessageHandler pipeline, TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(pipeline);
        ArgumentNullException.ThrowIfNull(clock);
        Pipeline = new(pipeline, disposeHandler: false);
        Clock = clock;
    }

    /// <summary>
    /// Gets the sender over the borrowed pipeline, for the SDK transport that is built on this one.
    /// </summary>
    internal HttpMessageInvoker Pipeline { get; }

    /// <summary>
    /// Gets the clock of every budget and provider wait, for the SDK transport that is built on this one.
    /// </summary>
    internal TimeProvider Clock { get; }

    /// <summary>
    /// Prevents credential forwarding and renews pooled connections for DNS changes.
    /// </summary>
    /// <returns>
    /// A new primary handler that follows no redirect, keeps no cookies and gives up connecting after
    /// 15 seconds. The caller owns it.
    /// </returns>
    public static SocketsHttpHandler CreatePrimaryHandler() => new()
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        AutomaticDecompression = DecompressionMethods.All,
        ConnectTimeout = TimeSpan.FromSeconds(15),
        PooledConnectionLifetime = TimeSpan.FromMinutes(2)
    };

    /// <summary>
    /// Sends one read and lets the caller inspect the response under the same deadline as the send.
    /// </summary>
    /// <typeparam name="TResult">What the reader makes of the response.</typeparam>
    /// <param name="organization">The organization address of the workspace connection.</param>
    /// <param name="address">The API address to read. It must belong to <paramref name="organization"/>.</param>
    /// <param name="routeTemplate">The route without its values, as diagnostics report it.</param>
    /// <param name="mediaType">The media type to accept.</param>
    /// <param name="credential">A workspace credential for Azure DevOps: approved, or anonymous.</param>
    /// <param name="budget">The time the send, its retries and the read may take together.</param>
    /// <param name="read">
    /// Classifies and reads the response. It runs for every attempt, also one that is sent again, and must
    /// finish within the token it receives.
    /// </param>
    /// <param name="cancellationToken">Cancels the read on behalf of the caller.</param>
    /// <returns>The result of <paramref name="read"/> for the final response.</returns>
    /// <remarks>
    /// An exception that <paramref name="read"/> throws for the final response passes on as it is. One that
    /// reports a transport failure, such as an <see cref="IOException"/>, fails the attempt instead and ends as a
    /// <see cref="ProviderUnreachableException"/>.
    /// </remarks>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="routeTemplate"/>, <paramref name="mediaType"/>, <paramref name="credential"/> or
    /// <paramref name="read"/> is <see langword="null"/>. Nothing was sent.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// The organization address is missing or no Azure DevOps Services address, the API address is missing or
    /// lies outside it, or the credential was not issued for a workspace read of Azure DevOps. Nothing was sent.
    /// </exception>
    /// <exception cref="ObjectDisposedException">The transport was disposed. Nothing was sent.</exception>
    /// <exception cref="ProviderUnreachableException">No usable answer arrived within the budget.</exception>
    /// <exception cref="OperationCanceledException">The caller cancelled.</exception>
    public async Task<TResult> ReadAsync<TResult>(Uri organization, Uri address, string routeTemplate, string mediaType,
        ProviderCredential credential, TimeSpan budget, Func<HttpResponseMessage, CancellationToken, Task<TResult>> read,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(routeTemplate);
        ArgumentNullException.ThrowIfNull(mediaType);
        ArgumentNullException.ThrowIfNull(credential);
        ArgumentNullException.ThrowIfNull(read);
        using var operation = new ProviderOperation(Clock, budget, cancellationToken);
        return await SendReadAsync(RequireOrganization(organization), address, routeTemplate, mediaType,
            credential, ProviderGrant.Workspace, operation, read, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Sends one raw REST read under a grant and a deadline that the caller holds.
    /// </summary>
    /// <typeparam name="TResult">What the reader makes of the response.</typeparam>
    /// <param name="organization">The admitted organization of the read.</param>
    /// <param name="address">The API address to read. It must belong to <paramref name="organization"/>.</param>
    /// <param name="routeTemplate">The route without its values, as diagnostics report it.</param>
    /// <param name="mediaType">The media type to accept.</param>
    /// <param name="credential">A credential for Azure DevOps under <paramref name="grant"/>.</param>
    /// <param name="grant">The grant the read is sent under.</param>
    /// <param name="operation">The deadline of the send, its retries and the read together.</param>
    /// <param name="read">Classifies and reads the response of every attempt, within the token it receives.</param>
    /// <param name="cancellationToken">Cancels the read on behalf of the caller.</param>
    /// <returns>The result of <paramref name="read"/> for the final response.</returns>
    /// <exception cref="InvalidOperationException">
    /// The API address lies outside the organization, or the credential was not issued for Azure DevOps under
    /// the grant or cannot be sent. Nothing was sent.
    /// </exception>
    /// <exception cref="ProviderUnreachableException">No usable answer arrived within the deadline.</exception>
    /// <exception cref="OperationCanceledException">The caller cancelled.</exception>
    internal async Task<TResult> SendReadAsync<TResult>(AdoOrganizationUrl organization, Uri address, string routeTemplate,
        string mediaType, ProviderCredential credential, ProviderGrant grant, ProviderOperation operation,
        Func<HttpResponseMessage, CancellationToken, Task<TResult>> read, CancellationToken cancellationToken)
    {
        // Epic builds the address of a raw read itself, so one outside the organization is a defect of the
        // caller and not an answer of the provider.
        if (!organization.Admits(address))
        {
            throw new InvalidOperationException("The Azure DevOps API address lies outside the admitted organization.");
        }

        if (!credential.IsAdmittedFor(CredentialProvider, grant) || !credential.CanBeSent)
        {
            throw new InvalidOperationException("The Azure DevOps request requires an admitted credential.");
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, address);
        request.Headers.UserAgent.ParseAdd("Epic.Connectors.Ado/1.0");
        request.Headers.Accept.ParseAdd(mediaType);
        if (credential.Secret is { } secret)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Basic",
                Convert.ToBase64String(Encoding.UTF8.GetBytes(":" + secret)));
        }

        using Activity? activity = AdoRequestActivity.Start(request, routeTemplate);
        bool dispatched = false;
        try
        {
            operation.Token.ThrowIfCancellationRequested();
            dispatched = true;
            return await ProviderRequest.ReadAsync(Pipeline, request, operation, replaySafe: true, activity, ReadResponseAsync, cancellationToken)
                .ConfigureAwait(false);

            Task<TResult> ReadResponseAsync(HttpResponseMessage response, CancellationToken token)
            {
                AdoRequestActivity.RecordResponse(activity, response);
                return read(response, token);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException(cancellationToken);
        }
        catch (Exception error) when (error is HttpRequestException or IOException
            or ProviderUnreachableException or OperationCanceledException)
        {
            var failure = ProviderUnreachableException.From(error, dispatched);
            AdoRequestActivity.RecordFailure(activity, error, failure.Cause);
            throw failure;
        }
    }

    /// <summary>
    /// Uses the transport clock when a caller classifies a throttling response.
    /// </summary>
    /// <param name="response">The answer of Azure DevOps.</param>
    /// <returns>The wait the answer states, or <see langword="null"/> when it states none that can be read.</returns>
    internal TimeSpan? ReadRetryAfter(HttpResponseMessage response) =>
        ProviderThrottling.RetryAfter(response, Clock.GetUtcNow());

    /// <summary>
    /// Releases the sender. The pipeline stays with the composition that owns it.
    /// </summary>
    public void Dispose() => Pipeline.Dispose();

    private static AdoOrganizationUrl RequireOrganization(Uri address) =>
        AdoOrganizationUrl.TryCreate(address, out AdoOrganizationUrl? organization)
            ? organization : throw new InvalidOperationException("The Azure DevOps organization address is unsupported.");
}
