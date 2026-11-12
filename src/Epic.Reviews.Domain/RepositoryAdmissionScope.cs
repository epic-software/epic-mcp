namespace Epic.Reviews.Domain;

/// <summary>
/// Scopes revision identity to a repository without granting access.
/// </summary>
/// <remarks>Immutable and safe for concurrent reads. Authored text is retained without normalization.</remarks>
public sealed record RepositoryAdmissionScope
{
    /// <summary>
    /// Repository identity; authentication and external-source admission remain application responsibilities.
    /// </summary>
    public RepositoryKey RepositoryKey { get; }

    /// <summary>
    /// Requires a repository identity to qualify revision references.
    /// </summary>
    /// <param name="repositoryKey">Repository identity; authentication and external-source admission remain application responsibilities.</param>
    /// <exception cref="ArgumentNullException">The repository key is null.</exception>
    public RepositoryAdmissionScope(RepositoryKey repositoryKey)
    {
        RepositoryKey = repositoryKey ?? throw new ArgumentNullException(nameof(repositoryKey));

    }
}
