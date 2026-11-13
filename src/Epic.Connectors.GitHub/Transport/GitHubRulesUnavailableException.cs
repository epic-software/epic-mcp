namespace Epic.Connectors.GitHub.Transport;

/// <summary>
/// Separates a disabled repository feature from failed token authorization.
/// </summary>
internal sealed class GitHubRulesUnavailableException : Exception
{
}
