using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Runtime.Loader;
using System.Text;
using System.Text.Json;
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
    internal const string CredentialProvider = "AzureDevOps";

    private static readonly ActivitySource s_source = new(AdoConnector.ActivitySourceName);
    private static readonly TimeSpan s_operationBudget = TimeSpan.FromSeconds(100);
    private readonly AdoConnectionCache _connections;
    private readonly HttpMessageInvoker _pipeline;
    private readonly TimeProvider _clock;
    private readonly AsyncLocal<SdkOperation?> _sdkOperation = new();

    /// <summary>
    /// Borrows the pipeline owned by Workspace composition.
    /// </summary>
    /// <param name="pipeline">
    /// The Azure DevOps provider pipeline. The transport does not dispose it, because the composition that
    /// created it also releases it.
    /// </param>
    /// <param name="clock">Measures operation budgets and interprets the date form of a provider wait.</param>
    public AdoTransport(HttpMessageHandler pipeline, TimeProvider clock)
    {
        _pipeline = new(pipeline, disposeHandler: false);
        _clock = clock;
        _connections = new(CreateConnection);
    }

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
    /// <exception cref="InvalidOperationException">
    /// The organization address is no Azure DevOps Services address, the API address lies outside it, or the
    /// credential was not issued for a workspace read of Azure DevOps. Nothing was sent.
    /// </exception>
    /// <exception cref="ProviderUnreachableException">No usable answer arrived within the budget.</exception>
    /// <exception cref="OperationCanceledException">The caller cancelled.</exception>
    public async Task<TResult> ReadAsync<TResult>(Uri organization, Uri address, string routeTemplate, string mediaType,
        ProviderCredential credential, TimeSpan budget, Func<HttpResponseMessage, CancellationToken, Task<TResult>> read,
        CancellationToken cancellationToken)
    {
        using var operation = new ProviderOperation(_clock, budget, cancellationToken);
        return await SendReadAsync(RequireOrganization(organization), address, routeTemplate, mediaType,
            credential, ProviderGrant.Workspace, operation, read, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Searches only for pull requests associated with the supplied commits in the admitted repository.
    /// </summary>
    /// <remarks>The Azure Repos query uses POST for a replay-safe read with a bounded JSON input.</remarks>
    public async Task<TResult> QueryCommitPullRequestsAsync<TResult>(Uri organization, string project, Guid repositoryId,
        IReadOnlyList<GitObjectId> commits, string routeTemplate, ProviderCredential credential, TimeSpan budget,
        Func<HttpResponseMessage, CancellationToken, Task<TResult>> read, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(project) || project is "." or ".."
            || project.Any(character => char.IsControl(character) || character is '/' or '\\'))
        {
            throw new ArgumentException("Supply one Azure DevOps project.", nameof(project));
        }

        ArgumentOutOfRangeException.ThrowIfEqual(repositoryId, Guid.Empty);
        ArgumentOutOfRangeException.ThrowIfZero(commits.Count);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(commits.Count, 25);
        AdoOrganizationUrl admitted = RequireOrganization(organization);
        var endpoint = new Uri(admitted.Value.AbsoluteUri.TrimEnd('/') + "/");
        var address = new Uri(endpoint, $"{Uri.EscapeDataString(project)}/_apis/git/repositories/{repositoryId:D}/pullrequestquery?api-version=7.1");
        string[] ids = commits.Select(commit => commit.Value).ToArray();
        using var content = new ByteArrayContent(JsonSerializer.SerializeToUtf8Bytes(new
        {
            queries = new[] { new { type = "lastMergeCommit", items = ids }, new { type = "commit", items = ids } }
        }));
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json");

        using var operation = new ProviderOperation(_clock, budget, cancellationToken);
        return await SendReadAsync(admitted, address, routeTemplate, "application/json", credential, ProviderGrant.Workspace,
            operation, read, content, cancellationToken).ConfigureAwait(false);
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
    internal Task<TResult> SendReadAsync<TResult>(AdoOrganizationUrl organization, Uri address, string routeTemplate,
        string mediaType, ProviderCredential credential, ProviderGrant grant, ProviderOperation operation,
        Func<HttpResponseMessage, CancellationToken, Task<TResult>> read, CancellationToken cancellationToken) =>
        SendReadAsync(organization, address, routeTemplate, mediaType, credential, grant, operation, read, content: null, cancellationToken);

    private async Task<TResult> SendReadAsync<TResult>(AdoOrganizationUrl organization, Uri address, string routeTemplate,
        string mediaType, ProviderCredential credential, ProviderGrant grant, ProviderOperation operation,
        Func<HttpResponseMessage, CancellationToken, Task<TResult>> read, HttpContent? content, CancellationToken cancellationToken)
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

        using var request = new HttpRequestMessage(content is null ? HttpMethod.Get : HttpMethod.Post, address) { Content = content };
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
            return await ProviderRequest.ReadAsync(_pipeline, request, operation, replaySafe: true, activity, ReadResponseAsync, cancellationToken)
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
            var failure = ProviderUnreachableException.From(error, dispatched);
            RecordFailure(activity, error, failure.Cause);
            throw failure;
        }
    }

    /// <summary>
    /// Uses the transport clock when a caller classifies a throttling response.
    /// </summary>
    internal TimeSpan? ReadRetryAfter(HttpResponseMessage response) =>
        ProviderThrottling.RetryAfter(response, _clock.GetUtcNow());

    /// <summary>
    /// Retires the cached SDK connections. The pipeline stays with the composition that owns it.
    /// </summary>
    public void Dispose()
    {
        _connections.Dispose();
        _pipeline.Dispose();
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

    private static AdoOrganizationUrl RequireOrganization(Uri address) =>
        AdoOrganizationUrl.TryCreate(address, out AdoOrganizationUrl? organization)
            ? organization : throw new InvalidOperationException("The Azure DevOps organization address is unsupported.");

    private static Activity? StartRequest(HttpRequestMessage request, string routeTemplate)
    {
        Activity? activity = s_source.StartActivity(request.Method.Method + " " + routeTemplate, ActivityKind.Client);
        activity?.SetTag("http.request.method", request.Method.Method);
        activity?.SetTag("http.route", routeTemplate);
        return activity;
    }

    private static void RecordResponse(Activity? activity, HttpResponseMessage response) =>
        activity?.SetTag("http.response.status_code", (int)response.StatusCode);

    private static void RecordFailure(Activity? activity, Exception error, ProviderFailureCause? cause = null)
    {
        activity?.SetStatus(ActivityStatusCode.Error);
        activity?.SetTag("error.type", error.GetType().FullName);
        if (cause is { } stopped)
        {
            activity?.SetTag("epic.failure.cause", stopped.ToString());
        }
    }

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
            cancellationToken.ThrowIfCancellationRequested();
            using Activity? activity = StartRequest(request, "azure-devops/sdk");
            try
            {
                bool read = IsRead(request.Method);
                if (!read)
                {
                    scope.RecordWrite();
                }
                HttpResponseMessage response = await ProviderRequest.SendBufferedAsync(owner._pipeline, request, scope.Deadline,
                    read, activity, SdkResponseLimit, cancellationToken).ConfigureAwait(false);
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
                var failure = ProviderUnreachableException.From(error, requestDispatched: true);
                RecordFailure(activity, error, failure.Cause);
                throw failure;
            }
            catch (Exception error) when (error is OperationCanceledException or ProviderUnreachableException
                or AdoResponseFailure or ProviderResponseTooLargeException)
            {
                RecordFailure(activity, error, (error as ProviderUnreachableException)?.Cause);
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
