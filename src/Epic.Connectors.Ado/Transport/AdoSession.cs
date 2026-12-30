using System.Diagnostics;
using Epic.Connectors.Ado.Rest.Addresses;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Workspace.Contracts;

namespace Epic.Connectors.Ado.Transport;

/// <summary>
/// Runs every operation of the connector through one sequence: admit the request, read the token, open a
/// connection, do the provider work, close the connection and describe a failure in the connector's own words.
/// </summary>
/// <remarks>
/// <para>
/// The token is read only after the request was admitted, and a connection is opened only for an organization
/// on Azure DevOps Services. An operation leases the current connection for its organization and credential.
/// </para>
/// <para>
/// A write runs in two steps on one connection: the reads that prepare it, and then the write itself. A failure
/// of the first step leaves no doubt, because nothing was sent yet. From the moment the write starts, a failure
/// without a usable answer may hide a completed write. The transport narrows that for its own connections: a
/// write step that fails before a changing request left, for example while the SDK discovers its resource
/// locations, leaves no doubt either. A substituted connection reports no requests and keeps the wider rule.
/// </para>
/// <para>
/// A caller that cancels gets its own token back for as long as nothing may have changed at Azure DevOps. A
/// write that left cannot be recalled, so a cancellation after that moment is reported like a lost answer: as a
/// failure that says the write may have completed.
/// </para>
/// <para>
/// A session holds no mutable state and is safe to use from any thread.
/// </para>
/// </remarks>
internal sealed class AdoSession
{
    private readonly Func<CancellationToken, ValueTask<Uri?>> _readConfiguredOrganization;
    private readonly AdoTransport _transport;
    private readonly IProviderCredentials _credentials;
    private readonly string? _missingTokenMessage;
    private readonly Func<Uri, string, IAdoConnection>? _createConnection;

    /// <summary>
    /// Keeps admission and response classification in the connector.
    /// </summary>
    internal AdoSession(Func<CancellationToken, ValueTask<Uri?>> readConfiguredOrganization, AdoTransport transport,
        IProviderCredentials credentials, string? missingTokenMessage, Func<Uri, string, IAdoConnection>? createConnection)
    {
        _readConfiguredOrganization = readConfiguredOrganization;
        _transport = transport;
        _credentials = credentials;
        _missingTokenMessage = missingTokenMessage;
        _createConnection = createConnection;
    }

    /// <summary>
    /// Reads the organization from Settings for an operation whose organization comes from somewhere else.
    /// </summary>
    /// <returns>The address as it is stored, or <see langword="null"/> when none is chosen.</returns>
    internal ValueTask<Uri?> ReadConfiguredOrganizationAsync(CancellationToken cancellationToken) =>
        _readConfiguredOrganization(cancellationToken);

    /// <summary>
    /// Admits an operation whose organization is the one from Settings.
    /// </summary>
    /// <returns>The organization that may receive the token.</returns>
    /// <exception cref="PullRequestAccessException">
    /// No organization is chosen, or the chosen one is no Azure DevOps Services address.
    /// </exception>
    internal async ValueTask<AdoOrganizationUrl> RequireConfiguredOrganizationAsync(CancellationToken cancellationToken)
    {
        Uri configured = await _readConfiguredOrganization(cancellationToken).ConfigureAwait(false)
            ?? throw AdoFailure.MissingOrganization();
        return AdoOrganizationUrl.TryCreate(configured, out AdoOrganizationUrl? organization)
            ? organization
            : throw AdoFailure.UntrustedOrganization();
    }

    /// <summary>
    /// Runs an operation that changes nothing at Azure DevOps.
    /// </summary>
    /// <typeparam name="TTarget">What the admission yields: the place at Azure DevOps the operation is about.</typeparam>
    /// <typeparam name="TResult">What the read returns.</typeparam>
    /// <param name="operation">The name diagnostics report.</param>
    /// <param name="admit">
    /// Validates the request without credentials and yields its target. It runs before the token is read and
    /// throws when the request is refused.
    /// </param>
    /// <param name="organizationOf">Reads from the target the organization that may receive the token.</param>
    /// <param name="read">The provider work, on a connection that is disposed afterwards.</param>
    /// <param name="cancellationToken">Cancels the operation on behalf of the caller.</param>
    /// <returns>The result of the read.</returns>
    /// <exception cref="PullRequestAccessException">
    /// The admission refused the request, no token is configured, the read refused its answer, or Azure DevOps
    /// refused, could not be reached or answered with malformed data.
    /// </exception>
    /// <exception cref="OperationCanceledException">The caller cancelled.</exception>
    internal Task<TResult> ReadAsync<TTarget, TResult>(
        string operation,
        Func<CancellationToken, ValueTask<TTarget>> admit,
        Func<TTarget, AdoOrganizationUrl> organizationOf,
        Func<IAdoConnection, TTarget, CancellationToken, Task<TResult>> read,
        CancellationToken cancellationToken) =>
        RunAsync(
            AdoOperation.Read(operation), admit, organizationOf,
            (connection, target, token) => Task.FromResult<Func<Task<TResult>>>(() => read(connection, target, token)),
            cancellationToken);

    /// <summary>
    /// Runs an operation that writes, in two steps on one connection.
    /// </summary>
    /// <typeparam name="TTarget">What the admission yields: the place at Azure DevOps the operation is about.</typeparam>
    /// <typeparam name="TResult">What the write returns.</typeparam>
    /// <param name="operation">The name diagnostics report.</param>
    /// <param name="admit">
    /// Validates the request without credentials and yields its target. It runs before the token is read and
    /// throws when the request is refused.
    /// </param>
    /// <param name="organizationOf">Reads from the target the organization that may receive the token.</param>
    /// <param name="prepare">
    /// Reads what the write needs and returns the write. It must not change anything at Azure DevOps itself.
    /// </param>
    /// <param name="cancellationToken">
    /// Cancels the operation on behalf of the caller until the write is sent. A sent write is never recalled.
    /// </param>
    /// <returns>The result of the write.</returns>
    /// <exception cref="PullRequestAccessException">
    /// As for a read. A failure sets <see cref="PullRequestAccessException.WriteMayHaveCompleted"/> only when
    /// the write was started and no usable answer says whether it was applied. That includes a caller that
    /// cancels after the write was sent.
    /// </exception>
    /// <exception cref="OperationCanceledException">
    /// The caller cancelled before the write was sent. The exception carries the caller's token.
    /// </exception>
    internal Task<TResult> WriteAsync<TTarget, TResult>(
        string operation,
        Func<CancellationToken, ValueTask<TTarget>> admit,
        Func<TTarget, AdoOrganizationUrl> organizationOf,
        Func<IAdoConnection, TTarget, CancellationToken, Task<Func<Task<TResult>>>> prepare,
        CancellationToken cancellationToken) =>
        RunAsync(AdoOperation.Write(operation), admit, organizationOf, prepare, cancellationToken);

    private Task<TResult> RunAsync<TTarget, TResult>(
        AdoOperation operation,
        Func<CancellationToken, ValueTask<TTarget>> admit,
        Func<TTarget, AdoOrganizationUrl> organizationOf,
        Func<IAdoConnection, TTarget, CancellationToken, Task<Func<Task<TResult>>>> prepare,
        CancellationToken cancellationToken) =>
        _transport.RunAsync(async scope =>
        {
            using Activity? activity = AdoDiagnostics.Start(operation);
            bool writeStarted = false;
            CancellationToken deadline = scope.Deadline.Token;
            try
            {
                deadline.ThrowIfCancellationRequested();
                TTarget target = await admit(deadline).ConfigureAwait(false);
                AdoOrganizationUrl organization = organizationOf(target);
                deadline.ThrowIfCancellationRequested();
                using IAdoConnection connection = _createConnection is { } factory
                    ? factory(organization.Value, ReadCredential().Secret!)
                    : _transport.Open(organization, ReadCredential, scope);
                Func<Task<TResult>> lastStep = await prepare(connection, target, deadline).ConfigureAwait(false);
                deadline.ThrowIfCancellationRequested();
                scope.StartWriteStep();
                writeStarted = operation.IsWrite;
                return await lastStep().ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested && !(writeStarted && scope.WriteMayBeSent))
            {
                // A cancelled read, and a write that was cancelled before it left, give the caller its own
                // token back. A write that left cannot be recalled, so its cancellation is a failure below.
                throw new OperationCanceledException(cancellationToken);
            }
            catch (PullRequestAccessException failure)
            {
                AdoDiagnostics.RecordFailure(activity, failure.Kind);
                throw;
            }
            catch (Exception error) when (AdoFailure.IsExpected(error))
            {
                PullRequestAccessException failure = AdoFailure.Translate(error, writeStarted && scope.WriteMayBeSent);
                AdoDiagnostics.RecordFailure(activity, failure.Kind, error, AdoFailure.ReadStatus(error),
                    cancellationToken.IsCancellationRequested);
                throw failure;
            }
        }, cancellationToken);

    private ProviderCredential ReadCredential()
    {
        ProviderCredential credential = _credentials.ForHost(AdoTransport.CredentialProvider);
        if (!credential.IsAdmittedFor(AdoTransport.CredentialProvider, ProviderGrant.Host))
        {
            throw AdoFailure.MissingToken("The configured Azure DevOps credential cannot be used for host operations.");
        }
        if (credential.Secret is null)
        {
            throw AdoFailure.MissingToken(_missingTokenMessage ?? (credential.MissingVariable is { } variable
                ? $"Set {variable} on the Epic host with Azure DevOps code and work item read access."
                : "No Azure DevOps token is configured."));
        }
        return credential;
    }
}
