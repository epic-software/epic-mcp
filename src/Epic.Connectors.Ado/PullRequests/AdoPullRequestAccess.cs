using System.Diagnostics;
using System.Runtime.CompilerServices;
using Epic.Reviews.Contracts.PullRequests;

namespace Epic.Connectors.Ado.PullRequests;

/// <summary>
/// Keeps preflight validation, connection ownership and failure policy identical for queries and comments.
/// </summary>
internal sealed class AdoPullRequestAccess
{
    private readonly Func<CancellationToken, ValueTask<Uri?>> _readConfiguredOrganization;
    private readonly Func<string?> _readToken;
    private readonly Func<AdoOrganizationUrl, string, IAdoConnection> _createConnection;

    /// <summary>
    /// Keeps credential discovery lazy while using the same execution path for every operation.
    /// </summary>
    internal AdoPullRequestAccess(
        Func<CancellationToken, ValueTask<Uri?>> readConfiguredOrganization,
        Func<string?> readToken)
        : this(readConfiguredOrganization, readToken, static (organization, token) => new AdoConnection(organization, token))
    {
    }

    /// <summary>
    /// Allows transport substitution without bypassing preflight validation or connection disposal.
    /// </summary>
    internal AdoPullRequestAccess(
        Func<CancellationToken, ValueTask<Uri?>> readConfiguredOrganization,
        Func<string?> readToken,
        Func<AdoOrganizationUrl, string, IAdoConnection> createConnection)
    {
        ArgumentNullException.ThrowIfNull(readConfiguredOrganization);
        ArgumentNullException.ThrowIfNull(readToken);
        ArgumentNullException.ThrowIfNull(createConnection);
        _readConfiguredOrganization = readConfiguredOrganization;
        _readToken = readToken;
        _createConnection = createConnection;
    }

    /// <summary>
    /// Shares connection and failure handling without inventing return values for commands.
    /// </summary>
    /// <param name="origin">The Git origin of the checkout.</param>
    /// <param name="identity">The pull request the operation is about, or nothing for a list.</param>
    /// <param name="action">The provider work, on a connection that is disposed afterwards.</param>
    /// <param name="isWrite">Whether the provider work changes anything at Azure DevOps.</param>
    /// <param name="cancellationToken">Cancels the operation on behalf of the caller.</param>
    /// <param name="operation">The name diagnostics report; the calling member by default.</param>
    internal async Task ExecuteAsync(
        string origin,
        PullRequestLocatorDto? identity,
        Func<IAdoConnection, AdoRepositoryAddress, Task> action,
        bool isWrite,
        CancellationToken cancellationToken,
        [CallerMemberName] string operation = "")
    {
        using Activity? activity = AdoDiagnostics.Start(operation, isWrite);
        try
        {
            await ExecuteCoreAsync(origin, identity, action, isWrite, activity, cancellationToken).ConfigureAwait(false);
        }
        catch (PullRequestAccessException failure)
        {
            AdoDiagnostics.RecordFailure(activity, failure.Kind);
            throw;
        }
    }

    private async Task ExecuteCoreAsync(
        string origin,
        PullRequestLocatorDto? identity,
        Func<IAdoConnection, AdoRepositoryAddress, Task> action,
        bool isWrite,
        Activity? activity,
        CancellationToken cancellationToken)
    {
        AdoRepositoryAddress address = await ReadAddressAsync(origin, cancellationToken).ConfigureAwait(false);
        if (identity is not null
            && identity.Repository.Organization != AdoRepositoryAddress.OrganizationKey(address.OrganizationUrl))
        {
            throw new PullRequestAccessException(
                "The selected repository belongs to another organization.", PullRequestFailureKind.IdentityMismatch);
        }

        if (!AdoOrganizationUrl.TryCreate(address.OrganizationUrl, out AdoOrganizationUrl? organization))
        {
            throw new PullRequestAccessException(
                "This checkout needs an Azure DevOps origin remote.", PullRequestFailureKind.Validation);
        }

        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            string? personalAccessToken = _readToken();
            if (string.IsNullOrWhiteSpace(personalAccessToken))
            {
                throw new PullRequestAccessException(
                    "Set EPIC_ADO_PAT on the Epic host with Azure DevOps code access.", PullRequestFailureKind.MissingCredentials);
            }

            using IAdoConnection connection = _createConnection(organization, personalAccessToken);
            await action(connection, address).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception error) when (AdoPullRequestFailure.IsExpected(error))
        {
            PullRequestAccessException failure = AdoPullRequestFailure.Translate(error, isWrite);
            AdoDiagnostics.RecordFailure(activity, failure.Kind, error, AdoPullRequestFailure.ReadStatus(error));
            throw failure;
        }
    }

    /// <summary>
    /// Routes observed results through the same lifetime and failure boundary as commands.
    /// </summary>
    internal async Task<T> ExecuteAsync<T>(
        string origin,
        PullRequestLocatorDto? identity,
        Func<IAdoConnection, AdoRepositoryAddress, Task<T>> action,
        bool isWrite,
        CancellationToken cancellationToken,
        [CallerMemberName] string operation = "")
    {
        T result = default!;
        await ExecuteAsync(origin, identity, async (connection, address) =>
        {
            result = await action(connection, address).ConfigureAwait(false);
        }, isWrite, cancellationToken, operation).ConfigureAwait(false);
        return result;
    }

    /// <summary>
    /// Canonicalizes accepted native encodings before they participate in identity comparisons or receipts.
    /// </summary>
    internal static (PullRequestLocatorDto Identity, int Number) ParseIdentity(
        PullRequestLocatorDto identity, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (identity?.Repository?.Provider != "ado"
            || !identity.TryGetNumber(out int number)
            || !Guid.TryParse(identity.Repository.NativeRepositoryId, out Guid repositoryId)
            || repositoryId == Guid.Empty
            || !Uri.TryCreate(identity.Repository.Organization, UriKind.Absolute, out Uri? organization)
            || organization.Scheme != Uri.UriSchemeHttps
            || !organization.IsDefaultPort
            || organization.UserInfo.Length != 0
            || organization.Query.Length != 0
            || organization.Fragment.Length != 0)
        {
            throw new PullRequestAccessException(
                "Choose a valid Azure DevOps pull request.", PullRequestFailureKind.Validation);
        }

        var canonicalIdentity = new PullRequestLocatorDto(
            new("ado", AdoRepositoryAddress.OrganizationKey(organization), repositoryId.ToString("D")),
            PullRequestLocatorDto.FormatNumber(number));
        return (canonicalIdentity, number);
    }

    private async ValueTask<AdoRepositoryAddress> ReadAddressAsync(string origin, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(origin);
        AdoRepositoryAddress address = AdoRepositoryAddress.Parse(origin)
            ?? throw new PullRequestAccessException(
                "This checkout needs an Azure DevOps origin remote.", PullRequestFailureKind.Validation);
        Uri? organization = await _readConfiguredOrganization(cancellationToken).ConfigureAwait(false);
        if (organization is not null
            && AdoRepositoryAddress.OrganizationKey(organization) != AdoRepositoryAddress.OrganizationKey(address.OrganizationUrl))
        {
            throw new PullRequestAccessException(
                "The checkout's Azure DevOps organization differs from Settings.", PullRequestFailureKind.Validation);
        }

        return address;
    }
}
