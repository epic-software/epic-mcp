using Epic.Connectors.Ado.Rest.Addresses;
using Epic.Connectors.Ado.Transport;
using Epic.Reviews.Contracts.Repositories;
using Microsoft.TeamFoundation.SourceControl.WebApi;

namespace Epic.Connectors.Ado.Repositories;

/// <summary>
/// Discovers the repositories of one project in the organization from Settings.
/// </summary>
internal sealed class AdoRepositoryService : IRepositoryService
{
    private readonly AdoSession _session;

    /// <summary>
    /// Creates the service on the session of its connector.
    /// </summary>
    internal AdoRepositoryService(AdoSession session) => _session = session;

    /// <inheritdoc />
    public async Task<IReadOnlyList<RepositoryInfoDto>> ListAsync(string scope, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scope);
        return await _session.ReadAsync<AdoOrganizationUrl, IReadOnlyList<RepositoryInfoDto>>(
            nameof(ListAsync),
            _session.RequireConfiguredOrganizationAsync,
            static organization => organization,
            async (connection, _, deadline) =>
            {
                GitHttpClient git = await connection.GetClientAsync<GitHttpClient>(deadline).ConfigureAwait(false);
                List<GitRepository> repositories = await git.GetRepositoriesAsync(scope, cancellationToken: deadline).ConfigureAwait(false);
                if (repositories is null)
                {
                    throw AdoFailure.InvalidResponse();
                }

                return repositories.Select(ToRepository).ToArray();
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Projects one repository, and rejects an answer without an identity, a name or a usable address.
    /// </summary>
    private static RepositoryInfoDto ToRepository(GitRepository? repository)
    {
        if (repository is null
            || repository.Id == Guid.Empty
            || string.IsNullOrWhiteSpace(repository.Name)
            || !Uri.TryCreate(repository.WebUrl, UriKind.Absolute, out Uri? webUrl))
        {
            throw AdoFailure.InvalidResponse();
        }

        return new RepositoryInfoDto(
            repository.Id.ToString("D"),
            repository.Name,
            repository.DefaultBranch is null ? null : GitRefs.BranchName(repository.DefaultBranch),
            webUrl);
    }
}
