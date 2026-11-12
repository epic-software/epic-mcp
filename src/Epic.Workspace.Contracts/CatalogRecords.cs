using Epic.Reviews.Contracts.Repositories;

namespace Epic.Workspace.Contracts;

/// <summary>
/// Keeps catalog destinations independent of Workspace aggregate state.
/// </summary>
public sealed record WorkspaceSummary(Guid Id, Guid OrganizationId, string Code, string Name);

/// <summary>
/// Supplies checkout access and labels without granting authority to change repository membership.
/// </summary>
/// <remarks>A null checkout path means no local checkout is recorded. It does not mean provider access is authorized.</remarks>
public sealed record RepositoryCheckout(Guid WorkspaceId, string WorkspaceName, Guid RepositoryId,
    string RepositoryName, string? ShortName, string? CheckoutPath);

/// <summary>
/// Allows provider target validation without leaking a Workspace repository model.
/// </summary>
public sealed record RepositoryRegistration(Guid RepositoryId, IReadOnlyList<HostedRepository> HostedRepositories);

/// <summary>
/// Preserves unresolved identities so old links cannot silently authorize provider requests.
/// </summary>
/// <remarks>A null identity means the provider repository is unresolved. The locator alone must not authorize a provider request.</remarks>
public sealed record HostedRepository(Guid ConnectionId, string RepositoryLocator, ProviderRepositoryDto? Identity);
