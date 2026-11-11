namespace Epic.Labs.Findings.Domain;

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
    /// Preserves supplied facts and rejects structurally incomplete input.
    /// </summary>
    /// <param name="repositoryKey">Repository identity; authentication and external-source admission remain application responsibilities.</param>
    /// <exception cref="ArgumentException">A required value is absent or related source values disagree.</exception>
    public RepositoryAdmissionScope(RepositoryKey repositoryKey)
    {
        RepositoryKey = repositoryKey ?? throw new ArgumentNullException(nameof(repositoryKey));

    }
}
