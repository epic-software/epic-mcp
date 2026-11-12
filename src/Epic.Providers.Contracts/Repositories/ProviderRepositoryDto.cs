namespace Epic.Providers.Contracts.Repositories;

/// <summary>
/// Carries a provider key without exposing either module's repository model.
/// </summary>
public sealed record ProviderRepositoryDto(string Provider, string Organization, string NativeRepositoryId);
