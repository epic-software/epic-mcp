using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Runtime.Loader;
using System.Text;
using Epic.Providers.Http;
using Epic.Workspace.Contracts;
using Microsoft.VisualStudio.Services.Common;
using Microsoft.VisualStudio.Services.WebApi;

namespace Epic.Connectors.Ado.Transport;

/// <summary>
/// Shares one provider pipeline between raw reads and cached SDK connections.
/// </summary>
public sealed class AdoTransport : IDisposable
{
    private static readonly ActivitySource s_source = new(AdoConnector.ActivitySourceName);
    private static readonly TimeSpan s_operationBudget = TimeSpan.FromSeconds(100);
    private readonly Dictionary<ConnectionKey, ConnectionEntry> _connections = [];
    private readonly Lock _gate = new();
    private readonly HttpMessageInvoker _pipeline;
    private readonly TimeProvider _clock;
    private readonly AsyncLocal<SdkOperation?> _sdkOperation = new();
    private bool _disposed;

    /// <summary>
    /// Borrows the pipeline owned by Workspace composition.
    /// </summary>
    public AdoTransport(HttpMessageHandler pipeline, TimeProvider clock)
    {
        _pipeline = new(pipeline, disposeHandler: false);
        _clock = clock;
    }

    /// <summary>
    /// Prevents credential forwarding and renews pooled connections for DNS changes.
    /// </summary>
    public static SocketsHttpHandler CreatePrimaryHandler() => new()
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        AutomaticDecompression = DecompressionMethods.All,
        ConnectTimeout = TimeSpan.FromSeconds(15),
        PooledConnectionLifetime = TimeSpan.FromMinutes(2)
    };

    /// <summary>
    /// Lets Workspace inspect a bounded response under the same deadline as the send.
    /// </summary>
    public async Task<TResult> ReadAsync<TResult>(Uri organization, Uri address, string routeTemplate, string mediaType,
        ProviderCredential credential, TimeSpan budget, Func<HttpResponseMessage, CancellationToken, Task<TResult>> read,
        CancellationToken cancellationToken)
    {
        if (credential.Grant != ProviderGrant.Workspace)
        {
            throw new InvalidOperationException("The Azure DevOps hosted read requires a workspace credential.");
        }

        using var operation = new ProviderOperation(_clock, budget, cancellationToken);
        return await SendReadAsync(RequireOrganization(organization), address, routeTemplate, mediaType,
            credential, operation, read, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Applies a single budget across admission, location discovery, SDK requests and response reads.
    /// </summary>
    internal async Task<TResult> RunAsync<TResult>(Func<SdkOperation, Task<TResult>> run, CancellationToken cancellationToken)
    {
        using var operation = new ProviderOperation(_clock, s_operationBudget, cancellationToken);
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
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            ProviderCredential credential = readCredential();
            if (credential.Provider != "AzureDevOps" || credential.Grant != ProviderGrant.Host
                || credential.IsInvalid || credential.Secret is null)
            {
                throw AdoFailure.MissingToken("The Azure DevOps SDK requires a usable Azure DevOps host credential.");
            }

            var key = new ConnectionKey(organization.Key, organization.Value, credential.Fingerprint);
            if (!_connections.TryGetValue(key, out ConnectionEntry? entry))
            {
                entry = CreateConnection(organization, credential);
                _connections.Add(key, entry);
            }

            entry.Retired = false;
            entry.Leases++;
            foreach (ConnectionKey previous in _connections.Keys.Where(previous => previous.Organization == key.Organization && previous != key).ToArray())
            {
                Retire(previous, _connections[previous]);
            }

            return new AdoConnection(entry.Connection, new AdoCommitReader(this, organization, credential, operation),
                () => Release(key, entry));
        }
    }

    /// <summary>
    /// Sends raw REST traffic through the same pipeline as the SDK.
    /// </summary>
    internal async Task<TResult> SendReadAsync<TResult>(AdoOrganizationUrl organization, Uri address, string routeTemplate,
        string mediaType, ProviderCredential credential, ProviderOperation operation,
        Func<HttpResponseMessage, CancellationToken, Task<TResult>> read, CancellationToken cancellationToken)
    {
        EnsureAddress(organization, address);
        if (credential.Provider != "AzureDevOps" || credential.IsInvalid || credential.Secret is null && !credential.IsAnonymous)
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

        using Activity? activity = StartRequest(request, routeTemplate);
        bool dispatched = false;
        try
        {
            operation.Token.ThrowIfCancellationRequested();
            dispatched = true;
            return await ProviderRequest.ReadAsync(_pipeline, request, operation, replaySafe: true, activity, ReadResponseAsync)
                .ConfigureAwait(false);

            Task<TResult> ReadResponseAsync(HttpResponseMessage response, CancellationToken token)
            {
                RecordResponse(activity, response);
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
            RecordFailure(activity, error);
            throw new ProviderUnreachableException(dispatched);
        }
    }

    /// <summary>
    /// Uses the transport clock when a caller classifies a throttling response.
    /// </summary>
    internal TimeSpan? ReadRetryAfter(HttpResponseMessage response) =>
        ProviderThrottling.RetryAfter(response, _clock.GetUtcNow());

    /// <inheritdoc />
    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            foreach (ConnectionKey key in _connections.Keys.ToArray())
            {
                Retire(key, _connections[key]);
            }
            _pipeline.Dispose();
        }
    }

    private ConnectionEntry CreateConnection(AdoOrganizationUrl organization, ProviderCredential credential)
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

    private void Retire(ConnectionKey key, ConnectionEntry entry)
    {
        entry.Retired = true;
        if (entry.Leases == 0)
        {
            _connections.Remove(key);
            entry.Dispose();
        }
    }

    private void Release(ConnectionKey key, ConnectionEntry entry)
    {
        lock (_gate)
        {
            entry.Leases--;
            if (entry.Leases == 0 && entry.Retired)
            {
                Retire(key, entry);
            }
        }
    }

    private static AdoOrganizationUrl RequireOrganization(Uri address) =>
        AdoOrganizationUrl.TryCreate(address, out AdoOrganizationUrl? organization)
            ? organization : throw new InvalidOperationException("The Azure DevOps organization address is unsupported.");

    private static void EnsureAddress(AdoOrganizationUrl organization, Uri? address)
    {
        if (address is null || !address.IsAbsoluteUri || address.Scheme != Uri.UriSchemeHttps || !address.IsDefaultPort
            || address.UserInfo.Length != 0 || address.Fragment.Length != 0)
        {
            throw new InvalidOperationException("The Azure DevOps API address is unsupported.");
        }

        string? path = address.Host == AdoOrganizationUrl.CloudHost
            ? address.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() : null;
        var endpoint = new Uri(address.GetLeftPart(UriPartial.Authority) + "/" + path);
        if (RequireOrganization(endpoint).Key != organization.Key)
        {
            throw new InvalidOperationException("The Azure DevOps API address belongs to a different organization.");
        }
    }

    private static Activity? StartRequest(HttpRequestMessage request, string routeTemplate)
    {
        Activity? activity = s_source.StartActivity(request.Method.Method + " " + routeTemplate, ActivityKind.Client);
        activity?.SetTag("http.request.method", request.Method.Method);
        activity?.SetTag("http.route", routeTemplate);
        return activity;
    }

    private static void RecordResponse(Activity? activity, HttpResponseMessage response) =>
        activity?.SetTag("http.response.status_code", (int)response.StatusCode);

    private static void RecordFailure(Activity? activity, Exception error)
    {
        activity?.SetStatus(ActivityStatusCode.Error);
        activity?.SetTag("error.type", error.GetType().FullName);
    }

    /// <summary>
    /// Carries the deadline and write-dispatch state for one SDK operation.
    /// </summary>
    internal sealed class SdkOperation(ProviderOperation deadline)
    {
        /// <summary>
        /// Bounds the SDK and raw commit reads with the same operation budget.
        /// </summary>
        internal ProviderOperation Deadline { get; } = deadline;

        /// <summary>
        /// Distinguishes a failed preparatory read from a dispatched write.
        /// </summary>
        internal bool WriteDispatched { get; set; }
    }

    private sealed record ConnectionKey(string Organization, Uri Endpoint, string Fingerprint);

    private sealed class ConnectionEntry(VssConnection connection, VssHttpMessageHandler handler) : IDisposable
    {
        internal VssConnection Connection { get; } = connection;
        internal int Leases { get; set; }
        internal bool Retired { get; set; }

        public void Dispose()
        {
            Connection.Dispose();
            handler.Dispose();
        }
    }

    // The SDK owns this wrapper. Disposing it cannot dispose the shared provider pipeline.
    private sealed class SdkHandler(AdoTransport owner, AdoOrganizationUrl organization) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            EnsureAddress(organization, request.RequestUri);
            SdkOperation scope = owner._sdkOperation.Value
                ?? throw new InvalidOperationException("Azure DevOps SDK calls require an operation budget.");
            cancellationToken.ThrowIfCancellationRequested();
            using Activity? activity = StartRequest(request, "azure-devops/sdk");
            try
            {
                if (request.Method != HttpMethod.Get && request.Method != HttpMethod.Head)
                {
                    scope.WriteDispatched = true;
                }
                HttpResponseMessage response = await ProviderRequest.SendBufferedAsync(owner._pipeline, request, scope.Deadline,
                    request.Method == HttpMethod.Get, activity, cancellationToken).ConfigureAwait(false);
                RecordResponse(activity, response);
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
                RecordFailure(activity, error);
                throw new ProviderUnreachableException(true);
            }
            catch (Exception error) when (error is OperationCanceledException or ProviderUnreachableException or AdoResponseFailure)
            {
                RecordFailure(activity, error);
                throw;
            }
        }
    }
}
