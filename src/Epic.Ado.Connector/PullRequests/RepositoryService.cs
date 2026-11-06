using Microsoft.TeamFoundation.SourceControl.WebApi;

namespace Epic.Ado.Connector.PullRequests;

/// <summary>
/// Reads repositories through the Azure DevOps Git client.
/// </summary>
public sealed class RepositoryService(GitHttpClient gitClient) : IRepositoryService
{
    /// <inheritdoc />
    public async Task<IReadOnlyList<RepositoryInfo>> ListAsync(string project, CancellationToken cancellationToken)
    {
        var repositories = await gitClient.GetRepositoriesAsync(project, cancellationToken: cancellationToken);
        return repositories
            .Select(repository => new RepositoryInfo(repository.Id, repository.Name,
                repository.DefaultBranch is null ? null : GitRefs.BranchName(repository.DefaultBranch), new Uri(repository.WebUrl)))
            .ToArray();
    }
}
