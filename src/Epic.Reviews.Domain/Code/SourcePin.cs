using Epic.Primitives;

namespace Epic.Reviews.Domain.Code;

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
    /// Pins examined source and checks that any supplied placement names the same repository and commit.
    /// </summary>
    /// <param name="repositoryKey">Repository containing the examined source.</param>
    /// <param name="commit">Nonblank exact source revision; no hash format is imposed.</param>
    /// <param name="codeReference">Optional placement, which must match the repository and commit.</param>
    /// <exception cref="ArgumentNullException">The repository or commit is null.</exception>
    /// <exception cref="InputRuleException">The commit is blank or the placement names a different repository or commit.</exception>
    public SourcePin(RepositoryKey repositoryKey, string commit, CodeReference? codeReference = null)
    {
        RepositoryKey = repositoryKey ?? throw new ArgumentNullException(nameof(repositoryKey));
        Commit = DomainGuard.Text(commit, nameof(commit));
        CodeReference = codeReference;
        if (codeReference is not null && (codeReference.RepositoryKey != repositoryKey || codeReference.Commit != commit))
        {
            throw new InputRuleException("Code placement must match the pinned repository and commit.", nameof(codeReference));
        }
    }
}
