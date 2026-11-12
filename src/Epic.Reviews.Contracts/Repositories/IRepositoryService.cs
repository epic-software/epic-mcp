namespace Epic.Reviews.Contracts.Repositories;

/// <summary>
/// Lets Reviews discover repositories without adopting native identifier formats.
/// </summary>
public interface IRepositoryService
{
    /// <summary>
    /// Uses the configured provider connection and its project or account discovery scope.
    /// </summary>
    Task<IReadOnlyList<RepositoryInfoDto>> ListAsync(string scope, CancellationToken cancellationToken);
}

/// <summary>
/// Keeps repository identity stable across display-name changes and empty default branches.
/// </summary>
public sealed record RepositoryInfoDto(string Id, string Name, string? DefaultBranch, Uri WebUrl);
