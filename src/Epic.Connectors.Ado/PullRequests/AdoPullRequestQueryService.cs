using Epic.Reviews.Contracts.PullRequests;
using Microsoft.TeamFoundation.SourceControl.WebApi;

namespace Epic.Connectors.Ado.PullRequests;

/// <summary>
/// Reads provider observations and evidence for the registered repository origin.
/// </summary>
public sealed class AdoPullRequestQueryService : IPullRequestQueryService
{
    private readonly AdoPullRequestAccess _access;
    private readonly Func<IAdoConnection, IPullRequestPolicyReader> _createPolicyReader;

    /// <summary>
    /// Keeps provider configuration outside Reviews use cases and defers credentials until a valid request.
    /// </summary>
    public AdoPullRequestQueryService(
        Func<CancellationToken, ValueTask<Uri?>> readConfiguredOrganization,
        Func<string?> readToken)
        : this(new AdoPullRequestAccess(readConfiguredOrganization, readToken), static connection => new AdoPullRequestPolicyReader(connection))
    {
    }

    /// <summary>
    /// Selects an owned SDK connection after origin, settings and credential admission.
    /// </summary>
    /// <param name="readConfiguredOrganization">Reads the trusted organization for the current operation.</param>
    /// <param name="readToken">Reads credentials only after request and organization validation.</param>
    /// <param name="createConnection">Creates the connection owned and disposed by each admitted operation.</param>
    public AdoPullRequestQueryService(
        Func<CancellationToken, ValueTask<Uri?>> readConfiguredOrganization, Func<string?> readToken,
        Func<Uri, string, IAdoConnection> createConnection)
        : this(new AdoPullRequestAccess(readConfiguredOrganization, readToken,
            (organization, token) => createConnection(organization.Value, token)), static connection => new AdoPullRequestPolicyReader(connection))
    {
        ArgumentNullException.ThrowIfNull(createConnection);
    }

    /// <summary>
    /// Uses the production preflight and connection lifetime when transport is substituted.
    /// </summary>
    internal AdoPullRequestQueryService(
        AdoPullRequestAccess access, Func<IAdoConnection, IPullRequestPolicyReader> createPolicyReader)
    {
        ArgumentNullException.ThrowIfNull(access);
        ArgumentNullException.ThrowIfNull(createPolicyReader);
        _access = access;
        _createPolicyReader = createPolicyReader;
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<PullRequestPreviewDto>> ListActiveAsync(string origin, CancellationToken cancellationToken) =>
        _access.ExecuteAsync<IReadOnlyList<PullRequestPreviewDto>>(origin, null, async (connection, address) =>
        {
            PullRequestService service = await CreatePullRequestServiceAsync(connection, cancellationToken).ConfigureAwait(false);
            IReadOnlyList<PullRequestInfo> pullRequests = await service.ListAsync(
                address.Project, address.Repository, cancellationToken).ConfigureAwait(false);
            DateTimeOffset observedAtUtc = DateTimeOffset.UtcNow;
            return pullRequests.Select(pullRequest =>
                AdoPullRequestMapping.CreatePreview(address, pullRequest, observedAtUtc)).ToArray();
        }, isWrite: false, cancellationToken);

    /// <inheritdoc />
    public async Task<PullRequestPreviewDto> GetAsync(
        string origin, PullRequestLocatorDto identity, CancellationToken cancellationToken)
    {
        (PullRequestLocatorDto canonicalIdentity, int pullRequestNumber) =
            AdoPullRequestAccess.ParseIdentity(identity, cancellationToken);
        return await _access.ExecuteAsync(origin, canonicalIdentity, async (connection, address) =>
        {
            PullRequestService service = await CreatePullRequestServiceAsync(connection, cancellationToken).ConfigureAwait(false);
            PullRequestInfo pullRequest = await service.ReadAsync(
                address.Project, address.Repository, pullRequestNumber, cancellationToken).ConfigureAwait(false);
            PullRequestPreviewDto preview = AdoPullRequestMapping.CreatePreview(address, pullRequest, DateTimeOffset.UtcNow);
            ValidatePullRequestIdentity(canonicalIdentity, preview.Observation);
            return preview;
        }, isWrite: false, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<PullRequestDetailsDto> GetDetailsAsync(
        string origin, PullRequestLocatorDto identity, CancellationToken cancellationToken)
    {
        (PullRequestLocatorDto canonicalIdentity, int pullRequestNumber) =
            AdoPullRequestAccess.ParseIdentity(identity, cancellationToken);
        return await _access.ExecuteAsync(origin, canonicalIdentity, async (connection, address) =>
        {
            PullRequestService service = await CreatePullRequestServiceAsync(connection, cancellationToken).ConfigureAwait(false);
            PullRequestDetail detail = await service.GetAsync(
                address.Project, address.Repository, pullRequestNumber, cancellationToken).ConfigureAwait(false);
            PullRequestSnapshotDto observation = AdoPullRequestMapping.CreateSnapshot(address, detail.Summary, DateTimeOffset.UtcNow);
            ValidatePullRequestIdentity(canonicalIdentity, observation);
            Uri webUrl = observation.WebUrl ?? throw AdoPullRequestFailure.InvalidResponse();
            return new PullRequestDetailsDto(observation, AdoPullRequestMapping.CreateEvidence(detail, webUrl));
        }, isWrite: false, cancellationToken).ConfigureAwait(false);
    }

    private static void ValidatePullRequestIdentity(PullRequestLocatorDto expected, PullRequestSnapshotDto observation)
    {
        if (observation.Identity != expected)
        {
            throw new PullRequestAccessException(
                "The provider returned a different pull request.", PullRequestFailureKind.IdentityMismatch);
        }
    }

    private async Task<PullRequestService> CreatePullRequestServiceAsync(
        IAdoConnection connection, CancellationToken cancellationToken)
    {
        GitHttpClient git = await connection.GetClientAsync<GitHttpClient>(cancellationToken).ConfigureAwait(false);
        return new PullRequestService(git, _createPolicyReader(connection));
    }
}
