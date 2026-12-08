namespace Epic.Reviews.Domain.Code;

/// <summary>
/// Pins authored source placement without claiming access authorization.
/// </summary>
/// <remarks>Immutable and safe for concurrent reads. Authored text is retained without normalization.</remarks>
public sealed record CodeReference
{
    /// <summary>
    /// Repository containing the referenced source.
    /// </summary>
    public RepositoryKey RepositoryKey { get; }

    /// <summary>
    /// Nonblank opaque source revision; no hash format is imposed.
    /// </summary>
    public string Commit { get; }

    /// <summary>
    /// Nonblank authored path; no filesystem access or normalization occurs.
    /// </summary>
    public string Path { get; }

    /// <summary>
    /// Optional authored range; endpoint conventions remain open.
    /// </summary>
    public LineRange? Lines { get; }

    /// <summary>
    /// Retains source coordinates without reading a checkout or checking that the revision exists.
    /// </summary>
    /// <param name="repositoryKey">Repository containing the referenced source.</param>
    /// <param name="commit">Nonblank opaque source revision; no hash format is imposed.</param>
    /// <param name="path">Nonblank authored path; no filesystem access or normalization occurs.</param>
    /// <param name="lines">Optional authored range; endpoint conventions remain open.</param>
    /// <exception cref="ArgumentNullException">The repository, commit or path is null.</exception>
    /// <exception cref="ReviewRuleException">The commit or path is blank.</exception>
    public CodeReference(RepositoryKey repositoryKey, string commit, string path, LineRange? lines = null)
    {
        RepositoryKey = repositoryKey ?? throw new ArgumentNullException(nameof(repositoryKey));
        Commit = DomainGuard.Text(commit, nameof(commit));
        Path = DomainGuard.Text(path, nameof(path));
        Lines = lines;

    }
}
