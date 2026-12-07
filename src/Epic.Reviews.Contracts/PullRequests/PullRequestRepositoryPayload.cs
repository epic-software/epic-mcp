namespace Epic.Reviews.Contracts.PullRequests;

/// <summary>
/// Keeps the provider repository identity stable on the wire.
/// </summary>
/// <param name="Provider">Provider of the repository: ado for Azure DevOps or github for GitHub.</param>
/// <param name="Organization">Organization or account that owns the repository at the provider.</param>
/// <param name="NativeRepositoryId">The provider's own ID of the repository.</param>
public sealed record PullRequestRepositoryPayload(string Provider, string Organization, string NativeRepositoryId);
