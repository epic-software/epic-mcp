namespace Epic.Providers.Contracts.PullRequests;

/// <summary>
/// Reports an unavailable pull request without exposing provider credentials.
/// </summary>
public sealed class PullRequestAccessException(string message) : Exception(message);
