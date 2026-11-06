namespace Epic.Ado.Connector.PullRequests;

/// <summary>
/// Reads the Git repositories of an Azure DevOps project.
/// </summary>
public interface IRepositoryService
{
    /// <summary>
    /// Lists the repositories of the project.
    /// </summary>
    /// <param name="project">Project name or id.</param>
    /// <param name="cancellationToken">Cancels the underlying request.</param>
    /// <returns>The repositories, in the order Azure DevOps returns them.</returns>
    Task<IReadOnlyList<RepositoryInfo>> ListAsync(string project, CancellationToken cancellationToken);
}
