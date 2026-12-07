namespace Epic.Workspace.Contracts;

/// <summary>
/// Carries a provider key without exposing either module's repository model.
/// </summary>
/// <param name="Provider">Provider of the repository: ado for Azure DevOps or github for GitHub.</param>
/// <param name="Organization">Organization or account that owns the repository at the provider.</param>
/// <param name="NativeRepositoryId">The provider's own ID of the repository.</param>
public sealed record ProviderRepositoryDto(string Provider, string Organization, string NativeRepositoryId);
