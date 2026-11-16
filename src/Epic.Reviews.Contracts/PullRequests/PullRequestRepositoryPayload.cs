namespace Epic.Reviews.Contracts.PullRequests;

/// <summary>
/// Keeps the provider repository identity stable on the wire.
/// </summary>
public sealed record PullRequestRepositoryPayload(string Provider, string Organization, string NativeRepositoryId);
