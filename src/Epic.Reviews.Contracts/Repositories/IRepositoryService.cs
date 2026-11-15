namespace Epic.Reviews.Contracts.Repositories;

/// <summary>
/// Lets Reviews discover repositories without adopting native identifier formats.
/// </summary>
public interface IRepositoryService
{
    /// <summary>
    /// Uses the configured provider connection and its project or account discovery scope.
    /// </summary>
    /// <exception cref="ArgumentException">
    /// <paramref name="scope"/> is empty, or is not a name the provider accepts for a project or an account.
    /// </exception>
    /// <exception cref="Epic.Reviews.Contracts.PullRequests.PullRequestAccessException">
    /// Credentials are missing or refused, the scope is not visible to them, or the provider refuses, cannot be
    /// reached or answers with malformed data.
    /// </exception>
    /// <exception cref="OperationCanceledException">The caller cancelled.</exception>
    Task<IReadOnlyList<RepositoryInfoDto>> ListAsync(string scope, CancellationToken cancellationToken);
}

/// <summary>
/// Keeps repository identity stable across display-name changes and empty default branches.
/// </summary>
public sealed record RepositoryInfoDto(string Id, string Name, string? DefaultBranch, Uri WebUrl);
