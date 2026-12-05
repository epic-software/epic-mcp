using System.ComponentModel;

namespace Epic.Workspace.Contracts;

/// <summary>
/// Carries a provider key without exposing either module's repository model.
/// </summary>
public sealed record ProviderRepositoryDto(
    [property: Description("Provider of the repository: ado for Azure DevOps or github for GitHub.")] string Provider,
    [property: Description("Organization or account that owns the repository at the provider.")] string Organization,
    [property: Description("The provider's own ID of the repository.")] string NativeRepositoryId);
