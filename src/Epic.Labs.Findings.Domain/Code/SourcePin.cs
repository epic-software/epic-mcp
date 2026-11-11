namespace Epic.Labs.Findings.Domain.Code;

/// <summary>
/// Identifies examined source without fabricating a file path.
/// </summary>
/// <remarks>Immutable and safe for concurrent reads. Authored text is retained without normalization.</remarks>
public sealed record SourcePin
{
    /// <summary>
    /// Repository containing the examined source.
    /// </summary>
    public RepositoryKey RepositoryKey { get; }
    /// <summary>
    /// Nonblank exact source revision; no hash format is imposed.
    /// </summary>
    public string Commit { get; }
    /// <summary>
    /// Optional placement, which must match the repository and commit.
    /// </summary>
    public CodeReference? CodeReference { get; }

    /// <summary>
    /// Preserves supplied facts and rejects structurally incomplete input.
    /// </summary>
    /// <param name="repositoryKey">Repository containing the examined source.</param>
    /// <param name="commit">Nonblank exact source revision; no hash format is imposed.</param>
    /// <param name="codeReference">Optional placement, which must match the repository and commit.</param>
    /// <exception cref="ArgumentException">A required value is absent or related source values disagree.</exception>
    public SourcePin(RepositoryKey repositoryKey, string commit, CodeReference? codeReference = null)
    {
        RepositoryKey = repositoryKey ?? throw new ArgumentNullException(nameof(repositoryKey));
        Commit = DomainGuard.Text(commit, nameof(commit));
        CodeReference = codeReference;
        if (codeReference is not null && (codeReference.RepositoryKey != repositoryKey || codeReference.Commit != commit))
            throw new ArgumentException("Code placement must match the pinned repository and commit.", nameof(codeReference));
    }
}
