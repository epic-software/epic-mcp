namespace Epic.Designer.Requests;

/// <summary>
/// The fields of a request that registers a hosted repository, as a PC resolved it at the provider.
/// </summary>
/// <param name="Provider">GitHub or AzureDevOps.</param>
/// <param name="ServiceUrl">Base URL of the provider.</param>
/// <param name="Organization">Organization or owner of the repository at the provider.</param>
/// <param name="NativeRepositoryId">The provider's stable ID of the repository.</param>
/// <param name="RepositoryLocator">The repository as the provider names it.</param>
/// <param name="RepositoryName">Display name of the repository.</param>
public sealed record RegisterGitSourceInput(string Provider, string ServiceUrl, string Organization, string NativeRepositoryId,
    string RepositoryLocator, string RepositoryName);
