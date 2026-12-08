namespace Epic.Providers.Http;

/// <summary>
/// Identifies the owned HTTP pipeline and its primary-handler registration.
/// </summary>
public enum ProviderEndpoint
{
    /// <summary>
    /// Uses GitHub's additional throttling signals.
    /// </summary>
    GitHub,

    /// <summary>
    /// Uses Azure DevOps Services response and throttling semantics.
    /// </summary>
    AzureDevOps
}
