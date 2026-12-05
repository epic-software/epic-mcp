using System.ComponentModel;

namespace Epic.Reviews.Contracts.PullRequests;

/// <summary>
/// Keeps the provider repository identity stable on the wire.
/// </summary>
public sealed record PullRequestRepositoryPayload(
    [property: Description("Provider of the repository: ado for Azure DevOps or github for GitHub.")] string Provider,
    [property: Description("Organization or account that owns the repository at the provider, as in reviews_catalog.")] string Organization,
    [property: Description("The provider's own ID of the repository, as in reviews_catalog.")] string NativeRepositoryId);
