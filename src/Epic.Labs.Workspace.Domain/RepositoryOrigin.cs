namespace Epic.Labs.Workspace.Domain;

/// <summary>
/// Records repository provenance independently of remote links.
/// </summary>
public enum RepositoryOrigin
{
    /// <summary>
    /// The source could not be established.
    /// </summary>
    Unknown,

    /// <summary>
    /// The repository originated locally.
    /// </summary>
    Local,

    /// <summary>
    /// The repository originated on GitHub.
    /// </summary>
    GitHub,

    /// <summary>
    /// The repository originated on Azure DevOps.
    /// </summary>
    AzureDevOps
}
