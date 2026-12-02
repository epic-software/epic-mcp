using System.Diagnostics;
using Epic.Reviews.Contracts.PullRequests;

namespace Epic.Connectors.Ado.Transport;

/// <summary>
/// Runs every operation of the connector through one sequence: admit the request, read the token, open a
/// connection, do the provider work, close the connection and describe a failure in the connector's own words.
/// </summary>
/// <remarks>
/// <para>
/// The token is read only after the request was admitted, and a connection is opened only for an organization
/// on Azure DevOps Services. Each operation owns its connection, so a changed token or organization is used by
/// the next operation.
/// </para>
/// <para>
/// A write runs in two steps on one connection: the reads that prepare it, and then the write itself. A failure
/// of the first step leaves no doubt, because nothing was sent yet. From the moment the write starts, a failure
/// without a usable answer may hide a completed write.
/// </para>
/// <para>
/// A session holds no mutable state and is safe to use from any thread.
/// </para>
/// </remarks>
internal sealed class AdoSession
{
    private readonly Func<CancellationToken, ValueTask<Uri?>> _readConfiguredOrganization;
    private readonly Func<string?> _readToken;
    private readonly string _missingTokenMessage;
    private readonly Func<AdoOrganizationUrl, string, IAdoConnection> _createConnection;

    /// <summary>
    /// Creates the session of one connector.
    /// </summary>
    /// <param name="readConfiguredOrganization">Reads the organization from Settings, or nothing when none is chosen.</param>
    /// <param name="readToken">Reads the access token, or nothing when none is configured.</param>
    /// <param name="missingTokenMessage">The instruction shown when no token is configured.</param>
    /// <param name="createConnection">Opens the connection that one operation owns and disposes.</param>
    internal AdoSession(
        Func<CancellationToken, ValueTask<Uri?>> readConfiguredOrganization,
        Func<string?> readToken,
        string missingTokenMessage,
        Func<AdoOrganizationUrl, string, IAdoConnection> createConnection)
    {
        _readConfiguredOrganization = readConfiguredOrganization;
        _readToken = readToken;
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
        Func<IAdoConnection, TTarget, Task<TResult>> read,
        CancellationToken cancellationToken) =>
        RunAsync(
            AdoOperation.Read(operation), admit, organizationOf,
            (connection, target) => Task.FromResult<Func<Task<TResult>>>(() => read(connection, target)),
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
    /// <param name="cancellationToken">Cancels the operation on behalf of the caller.</param>
    /// <returns>The result of the write.</returns>
    /// <exception cref="PullRequestAccessException">
    /// As for a read. A failure sets <see cref="PullRequestAccessException.WriteMayHaveCompleted"/> only when
    /// the write was started and no usable answer says whether it was applied.
    /// </exception>
    /// <exception cref="OperationCanceledException">The caller cancelled.</exception>
    internal Task<TResult> WriteAsync<TTarget, TResult>(
        string operation,
        Func<CancellationToken, ValueTask<TTarget>> admit,
        Func<TTarget, AdoOrganizationUrl> organizationOf,
        Func<IAdoConnection, TTarget, Task<Func<Task<TResult>>>> prepare,
        CancellationToken cancellationToken) =>
        RunAsync(AdoOperation.Write(operation), admit, organizationOf, prepare, cancellationToken);

    private async Task<TResult> RunAsync<TTarget, TResult>(
        AdoOperation operation,
        Func<CancellationToken, ValueTask<TTarget>> admit,
        Func<TTarget, AdoOrganizationUrl> organizationOf,
        Func<IAdoConnection, TTarget, Task<Func<Task<TResult>>>> prepare,
        CancellationToken cancellationToken)
    {
        using Activity? activity = AdoDiagnostics.Start(operation);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            TTarget target = await admit(cancellationToken).ConfigureAwait(false);
            AdoOrganizationUrl organization = organizationOf(target);
            cancellationToken.ThrowIfCancellationRequested();
            bool writeStarted = false;
            try
            {
                string? token = _readToken();
                if (string.IsNullOrWhiteSpace(token))
                {
                    throw AdoFailure.MissingToken(_missingTokenMessage);
                }

                using IAdoConnection connection = _createConnection(organization, token);
                Func<Task<TResult>> lastStep = await prepare(connection, target).ConfigureAwait(false);

                // Only from here on can a failure hide a completed write.
                writeStarted = operation.IsWrite;
                return await lastStep().ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception error) when (AdoFailure.IsExpected(error))
            {
                PullRequestAccessException failure = AdoFailure.Translate(error, writeStarted);
                AdoDiagnostics.RecordFailure(activity, failure.Kind, error, AdoFailure.ReadStatus(error));
                throw failure;
            }
        }
        catch (PullRequestAccessException failure)
        {
            AdoDiagnostics.RecordFailure(activity, failure.Kind);
            throw;
        }
    }
}
