namespace Epic.Workspace.Contracts;

/// <summary>
/// Tells who can read a hosted repository, as its provider states it.
/// </summary>
public enum HostedRepositoryVisibility
{
    /// <summary>
    /// Anyone can read the repository without a credential.
    /// </summary>
    Public,

    /// <summary>
    /// Everything else the provider states, such as the internal repositories of GitHub.
    /// </summary>
    Private
}
