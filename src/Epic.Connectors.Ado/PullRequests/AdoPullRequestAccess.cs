using Epic.Connectors.Ado.Rest.Addresses;
using Epic.Connectors.Ado.Transport;
using Epic.Reviews.Contracts.PullRequests;
using Microsoft.TeamFoundation.SourceControl.WebApi;

namespace Epic.Connectors.Ado.PullRequests;

/// <summary>
/// Admits pull request operations by the origin of the checkout and the identity of the pull request, and
/// runs them through the session of the connector.
/// </summary>
/// <remarks>
/// The admission reads no credentials. It refuses, in this order: an identity that cannot be read, an origin
/// that names no Azure DevOps repository, an organization that differs from the one in Settings, and an
/// identity of another organization than the origin.
/// </remarks>
internal sealed class AdoPullRequestAccess
{
    private readonly AdoSession _session;

    /// <summary>
    /// Creates the admission for the pull request services of one connector.
    /// </summary>
    internal AdoPullRequestAccess(AdoSession session) => _session = session;

    /// <summary>
    /// Runs a read that is about a whole repository, such as a list of pull requests.
    /// </summary>
    /// <typeparam name="T">What the read returns.</typeparam>
    /// <param name="operation">The name diagnostics report.</param>
    /// <param name="origin">The Git origin of the checkout.</param>
    /// <param name="read">The provider work, with the Git client and the repository the origin names.</param>
    /// <param name="cancellationToken">Cancels the operation on behalf of the caller.</param>
    /// <returns>The result of the read.</returns>
    internal Task<T> ReadRepositoryAsync<T>(
        string operation,
        string origin,
        Func<GitHttpClient, AdoRepositoryAddress, CancellationToken, Task<T>> read,
        CancellationToken cancellationToken) =>
        _session.ReadAsync(
            operation,
            token => AdmitRepositoryAsync(origin, token),
            static address => address.Organization,
            async (connection, address, deadline) =>
            {
                GitHttpClient git = await connection.GetClientAsync<GitHttpClient>(deadline).ConfigureAwait(false);
                return await read(git, address, deadline).ConfigureAwait(false);
            },
            cancellationToken);

    /// <summary>
    /// Runs a read of one pull request.
    /// </summary>
    /// <typeparam name="T">What the read returns.</typeparam>
    /// <param name="operation">The name diagnostics report.</param>
    /// <param name="origin">The Git origin of the checkout.</param>
    /// <param name="locator">The identity of the pull request as Reviews holds it.</param>
    /// <param name="read">The provider work, in the scope of the admitted pull request.</param>
    /// <param name="cancellationToken">Cancels the operation on behalf of the caller.</param>
    /// <returns>The result of the read.</returns>
    internal Task<T> ReadAsync<T>(
        string operation,
        string origin,
        PullRequestLocatorDto? locator,
        Func<AdoPullRequestScope, Task<T>> read,
        CancellationToken cancellationToken) =>
        _session.ReadAsync(
            operation,
            token => AdmitPullRequestAsync(origin, locator, token),
            static admitted => admitted.Address.Organization,
            async (connection, admitted, deadline) =>
                await read(await OpenScopeAsync(connection, admitted, deadline).ConfigureAwait(false)).ConfigureAwait(false),
            cancellationToken);

    /// <summary>
    /// Runs a write to one pull request that answers with a receipt, in two steps on one connection: the reads
    /// that prepare it, and then the write they return.
    /// </summary>
    /// <remarks>
    /// A failure of the first step leaves no doubt, because nothing was sent yet. From the moment the returned
    /// write starts, a failure without a usable answer may hide a completed write. A caller that cancels after
    /// that moment gets such a failure and no cancellation, because a sent write is never recalled.
    /// </remarks>
    /// <typeparam name="T">What the write returns.</typeparam>
    /// <param name="operation">The name diagnostics report.</param>
    /// <param name="origin">The Git origin of the checkout.</param>
    /// <param name="locator">The identity of the pull request as Reviews holds it.</param>
    /// <param name="prepare">
    /// Reads what the write needs, in the scope of the admitted pull request, and returns the write. It must
    /// not change anything at Azure DevOps itself.
    /// </param>
    /// <param name="cancellationToken">Cancels the operation on behalf of the caller.</param>
    /// <returns>The result of the write.</returns>
    internal Task<T> WriteAsync<T>(
        string operation,
        string origin,
        PullRequestLocatorDto? locator,
        Func<AdoPullRequestScope, Task<Func<Task<T>>>> prepare,
        CancellationToken cancellationToken) =>
        _session.WriteAsync(
            operation,
            token => AdmitPullRequestAsync(origin, locator, token),
            static admitted => admitted.Address.Organization,
            async (connection, admitted, deadline) =>
                await prepare(await OpenScopeAsync(connection, admitted, deadline).ConfigureAwait(false)).ConfigureAwait(false),
            cancellationToken);

    /// <summary>
    /// Runs a write to one pull request that answers with nothing, in the same two steps as a write with a
    /// receipt.
    /// </summary>
    /// <param name="operation">The name diagnostics report.</param>
    /// <param name="origin">The Git origin of the checkout.</param>
    /// <param name="locator">The identity of the pull request as Reviews holds it.</param>
    /// <param name="prepare">
    /// Reads what the write needs, in the scope of the admitted pull request, and returns the write. It must
    /// not change anything at Azure DevOps itself.
    /// </param>
    /// <param name="cancellationToken">Cancels the operation on behalf of the caller.</param>
    internal Task WriteAsync(
        string operation,
        string origin,
        PullRequestLocatorDto? locator,
        Func<AdoPullRequestScope, Task<Func<Task>>> prepare,
        CancellationToken cancellationToken) =>
        WriteAsync<bool>(operation, origin, locator, async scope =>
        {
            Func<Task> write = await prepare(scope).ConfigureAwait(false);
            return async () =>
            {
                await write().ConfigureAwait(false);
                return true;
            };
        }, cancellationToken);

    /// <summary>
    /// Resolves the Git client and gathers what an operation on one pull request needs.
    /// </summary>
    private static async Task<AdoPullRequestScope> OpenScopeAsync(
        IAdoConnection connection, AdmittedPullRequest admitted, CancellationToken cancellationToken)
    {
        GitHttpClient git = await connection.GetClientAsync<GitHttpClient>(cancellationToken).ConfigureAwait(false);
        return new AdoPullRequestScope(connection, git, admitted.Address, admitted.Identity, cancellationToken);
    }

    private async ValueTask<AdoRepositoryAddress> AdmitRepositoryAsync(string origin, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(origin);
        var address = AdoRepositoryAddress.Require(origin);
        Uri? configured = await _session.ReadConfiguredOrganizationAsync(cancellationToken).ConfigureAwait(false);
        if (configured is not null
            && (!AdoOrganizationUrl.TryCreate(configured, out AdoOrganizationUrl? organization) || organization.Key != address.Organization.Key))
        {
            throw new PullRequestAccessException(
                "The checkout's Azure DevOps organization differs from Settings.", PullRequestFailureKind.Validation);
        }

        return address;
    }

    private async ValueTask<AdmittedPullRequest> AdmitPullRequestAsync(
        string origin, PullRequestLocatorDto? locator, CancellationToken cancellationToken)
    {
        var identity = AdoPullRequestIdentity.Parse(locator);
        AdoRepositoryAddress address = await AdmitRepositoryAsync(origin, cancellationToken).ConfigureAwait(false);
        if (identity.OrganizationKey != address.Organization.Key)
        {
            throw new PullRequestAccessException(
                "The selected repository belongs to another organization.", PullRequestFailureKind.IdentityMismatch);
        }

        return new AdmittedPullRequest(address, identity);
    }

    /// <summary>
    /// What the admission of a pull request operation yields.
    /// </summary>
    private sealed record AdmittedPullRequest(AdoRepositoryAddress Address, AdoPullRequestIdentity Identity);
}
