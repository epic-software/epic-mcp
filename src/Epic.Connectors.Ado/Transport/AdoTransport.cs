using System.Diagnostics;
using System.Runtime.Loader;
using Epic.Connectors.Ado.Rest.Addresses;
using Epic.Connectors.Ado.Rest.Transport;
using Epic.Providers.Http;
using Epic.Workspace.Contracts;
using Microsoft.VisualStudio.Services.Common;
using Microsoft.VisualStudio.Services.WebApi;

namespace Epic.Connectors.Ado.Transport;

/// <summary>
/// Sends every Azure DevOps request of the host through one provider pipeline: the raw reads and the requests
/// of the SDK alike.
/// </summary>
/// <remarks>
/// <para>
/// A request leaves only for an address of the admitted organization and only with a credential that was
/// issued for Azure DevOps under the grant of the request.
/// </para>
/// <para>
/// The transport is built on an <see cref="AdoRestTransport"/>. Its raw reads go through that transport, and
/// its SDK requests use the pipeline and the clock of that transport, so both share one pipeline and one clock.
/// </para>
/// <para>
/// An instance is shared by all operations of the host and is safe to use from any thread. The state of one
/// SDK operation flows with its asynchronous context, so concurrent operations do not see each other's
/// deadline. Dispose the transport once, after the last operation ended.
/// </para>
/// </remarks>
public sealed class AdoTransport : IDisposable
{
    // The SDK buffers an answer before it reads it. List answers are paged, so an answer of this size is no
    // metadata any more, and reading it would only serve to exhaust the memory of the host.
    private const long SdkResponseLimit = 32 * 1024 * 1024;

    /// <summary>
    /// Names Azure DevOps the way a credential names its provider.
    /// </summary>
    internal const string CredentialProvider = AdoRestTransport.CredentialProvider;

    private static readonly TimeSpan s_operationBudget = TimeSpan.FromSeconds(100);
    private readonly AdoConnectionCache _connections;
    private readonly AdoRestTransport _rest;
    private readonly bool _ownsRest;
    private readonly AsyncLocal<SdkOperation?> _sdkOperation = new();

    // A borrowed raw transport outlives this one, so its own disposal cannot stop the sends of this transport.
    private volatile bool _disposed;

    /// <summary>
    /// Borrows the pipeline owned by Workspace composition and creates the raw transport on it.
    /// </summary>
    /// <remarks>
    /// The transport owns the raw transport it creates here and disposes it. A host that also composes the
    /// hosted readers passes its one <see cref="AdoRestTransport"/> to the other constructor instead.
    /// </remarks>
    /// <param name="pipeline">
    /// The Azure DevOps provider pipeline. The transport does not dispose it, because the composition that
    /// created it also releases it.
    /// </param>
    /// <param name="clock">Measures operation budgets and interprets the date form of a provider wait.</param>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="pipeline"/> or <paramref name="clock"/> is <see langword="null"/>.
    /// </exception>
    public AdoTransport(HttpMessageHandler pipeline, TimeProvider clock)
    {
        _rest = new(pipeline, clock);
        _ownsRest = true;
        _connections = new(CreateConnection);
    }

    /// <summary>
    /// Builds the SDK transport on the raw transport of the host, so both send through its pipeline.
    /// </summary>
    /// <param name="rest">
    /// The raw transport of the host. This transport does not dispose it, because the composition that created
    /// it also releases it, after this transport.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="rest"/> is <see langword="null"/>.</exception>
    public AdoTransport(AdoRestTransport rest)
    {
        ArgumentNullException.ThrowIfNull(rest);
        _rest = rest;
        _connections = new(CreateConnection);
    }

    /// <summary>
    /// Prevents credential forwarding and renews pooled connections for DNS changes.
    /// </summary>
    /// <returns>
    /// A new primary handler that follows no redirect, keeps no cookies and gives up connecting after
    /// 15 seconds. The caller owns it.
    /// </returns>
    public static SocketsHttpHandler CreatePrimaryHandler() => AdoRestTransport.CreatePrimaryHandler();

    /// <summary>
    /// Lets Workspace inspect a bounded response under the same deadline as the send.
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
    /// The organization address is no Azure DevOps Services address, the API address lies outside it, or the
    /// credential was not issued for a workspace read of Azure DevOps. Nothing was sent.
    /// </exception>
    /// <exception cref="ObjectDisposedException">
    /// This transport, or the raw transport it is built on, was disposed. Nothing was sent.
    /// </exception>
    /// <exception cref="ProviderUnreachableException">No usable answer arrived within the budget.</exception>
    /// <exception cref="OperationCanceledException">The caller cancelled.</exception>
    public async Task<TResult> ReadAsync<TResult>(Uri organization, Uri address, string routeTemplate, string mediaType,
        ProviderCredential credential, TimeSpan budget, Func<HttpResponseMessage, CancellationToken, Task<TResult>> read,
        CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return await _rest.ReadAsync(organization, address, routeTemplate, mediaType, credential, budget, read, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Applies a single budget across admission, location discovery, SDK requests and response reads.
    /// </summary>
    internal async Task<TResult> RunAsync<TResult>(Func<SdkOperation, Task<TResult>> run, CancellationToken cancellationToken)
    {
        using var operation = new ProviderOperation(_rest.Clock, s_operationBudget, cancellationToken);
        SdkOperation? previous = _sdkOperation.Value;
        var scope = new SdkOperation(operation);
        _sdkOperation.Value = scope;
        try
        {
            return await run(scope).ConfigureAwait(false);
        }
        finally
        {
            _sdkOperation.Value = previous;
        }
    }

    /// <summary>
    /// Pins the current connection until this operation finishes, including during PAT rotation.
    /// </summary>
    internal IAdoConnection Open(AdoOrganizationUrl organization, Func<ProviderCredential> readCredential, SdkOperation operation)
    {
        AdoConnectionCache.Lease lease = _connections.Open(organization, () =>
        {
            ProviderCredential credential = readCredential();
            return credential.IsAdmittedFor(CredentialProvider, ProviderGrant.Host) && credential.Secret is not null
                ? credential
                : throw AdoFailure.MissingToken("The Azure DevOps SDK requires a usable Azure DevOps host credential.");
        });
        operation.ObserveRequests();
        return new AdoConnection(lease.Connection, new AdoCommitReader(this, organization, lease.Credential, operation), lease.Release);
    }

    /// <summary>
    /// Sends raw REST traffic through the same pipeline as the SDK.
    /// </summary>
    /// <exception cref="ObjectDisposedException">This transport was disposed. Nothing was sent.</exception>
    internal async Task<TResult> SendReadAsync<TResult>(AdoOrganizationUrl organization, Uri address, string routeTemplate,
        string mediaType, ProviderCredential credential, ProviderGrant grant, ProviderOperation operation,
        Func<HttpResponseMessage, CancellationToken, Task<TResult>> read, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return await _rest.SendReadAsync(organization, address, routeTemplate, mediaType, credential, grant, operation, read,
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Uses the transport clock when a caller classifies a throttling response.
    /// </summary>
    internal TimeSpan? ReadRetryAfter(HttpResponseMessage response) => _rest.ReadRetryAfter(response);

    /// <summary>
    /// Stops the sends of this transport and retires the cached SDK connections, and the raw transport when this
    /// transport created it. A raw transport that was passed in, and the pipeline, stay with the composition that
    /// owns them.
    /// </summary>
    public void Dispose()
    {
        _disposed = true;
        _connections.Dispose();
        if (_ownsRest)
        {
            _rest.Dispose();
        }
    }

    private AdoConnectionCache.Entry CreateConnection(AdoOrganizationUrl organization, ProviderCredential credential)
    {
        using AssemblyLoadContext.ContextualReflectionScope reflection = AssemblyLoadContext.EnterContextualReflection(typeof(AdoTransport).Assembly);
        VssHttpRequestSettings settings = VssClientHttpRequestSettings.Default.Clone();
        settings.MaxRetryRequest = 0;
        settings.SendTimeout = s_operationBudget;
        var sdkCredentials = new VssBasicCredential(string.Empty, credential.Secret!);
        var handler = new VssHttpMessageHandler(sdkCredentials, settings, CreateSdkHandler(organization));
        return new(new VssConnection(organization.Value, handler, []), handler);
    }

    /// <summary>
    /// Connects a VSS client to the shared handler under its admitted organization.
    /// </summary>
    internal HttpMessageHandler CreateSdkHandler(AdoOrganizationUrl organization) => new SdkHandler(this, organization);

    /// <summary>
    /// Carries the deadline and write-dispatch state for one SDK operation.
    /// </summary>
    /// <remarks>
    /// The requests of one operation may complete on different threads, so the state is read and written as
    /// volatile fields. An instance belongs to one operation and is never shared between operations.
    /// </remarks>
    internal sealed class SdkOperation(ProviderOperation deadline)
    {
        private volatile bool _observed;
        private volatile bool _writeSent;

        /// <summary>
        /// Bounds the SDK and raw commit reads with the same operation budget.
        /// </summary>
        internal ProviderOperation Deadline { get; } = deadline;

        /// <summary>
        /// Tells whether a failure of the write step may hide a completed write.
        /// </summary>
        /// <remarks>
        /// Only a connection opened by this transport reports its requests. For any other connection the write
        /// counts as sent from the moment its step starts, because that answer never hides a completed write.
        /// </remarks>
        /// <value>
        /// <see langword="false"/> only when this transport observed the step and saw no changing request leave.
        /// </value>
        internal bool WriteMayBeSent => !_observed || _writeSent;

        /// <summary>
        /// Records that the requests of this operation pass through this transport.
        /// </summary>
        internal void ObserveRequests() => _observed = true;

        /// <summary>
        /// Forgets the requests of the preparing reads, so that only the write step is judged.
        /// </summary>
        internal void StartWriteStep() => _writeSent = false;

        /// <summary>
        /// Records that a request that may change Azure DevOps was handed to the pipeline.
        /// </summary>
        internal void RecordWrite() => _writeSent = true;
    }

    // The SDK owns this wrapper. Disposing it cannot dispose the shared provider pipeline.
    private sealed class SdkHandler(AdoTransport owner, AdoOrganizationUrl organization) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            // The SDK takes its addresses from the locations that Azure DevOps reports. An address outside the
            // organization is an answer that cannot be followed, and it is refused before anything is sent.
            if (!organization.Admits(request.RequestUri))
            {
                throw new AdoAddressFailure();
            }

            SdkOperation scope = owner._sdkOperation.Value
                ?? throw new InvalidOperationException("Azure DevOps SDK calls require an operation budget.");
            ObjectDisposedException.ThrowIf(owner._disposed, owner);
            cancellationToken.ThrowIfCancellationRequested();
            using Activity? activity = AdoRequestActivity.Start(request, "azure-devops/sdk");
            try
            {
                bool read = IsRead(request.Method);
                if (!read)
                {
                    scope.RecordWrite();
                }
                HttpResponseMessage response = await ProviderRequest.SendBufferedAsync(owner._rest.Pipeline, request, scope.Deadline,
                    read, activity, SdkResponseLimit, cancellationToken).ConfigureAwait(false);
                AdoRequestActivity.RecordResponse(activity, response);
                if (ProviderThrottling.IsTransient(response.StatusCode))
                {
                    using (response)
                    {
                        throw new AdoResponseFailure(response.StatusCode, owner.ReadRetryAfter(response));
                    }
                }
                return response;
            }
            catch (Exception error) when (error is HttpRequestException or IOException)
            {
                var failure = ProviderUnreachableException.From(error, requestDispatched: true);
                AdoRequestActivity.RecordFailure(activity, error, failure.Cause);
                throw failure;
            }
            catch (Exception error) when (error is OperationCanceledException or ProviderUnreachableException
                or AdoResponseFailure or ProviderResponseTooLargeException)
            {
                AdoRequestActivity.RecordFailure(activity, error, (error as ProviderUnreachableException)?.Cause);
                throw;
            }
        }

        // GET, HEAD and OPTIONS change nothing at Azure DevOps, so they may be sent again and never count as a
        // write. The SDK discovers its resource locations with OPTIONS before the first request to an area. Any
        // other method may change something, also where the SDK reads with POST.
        private static bool IsRead(HttpMethod method) =>
            method == HttpMethod.Get || method == HttpMethod.Head || method == HttpMethod.Options;
    }
}
