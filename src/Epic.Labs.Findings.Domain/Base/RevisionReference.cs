namespace Epic.Labs.Findings.Domain;

/// <summary>
/// Keeps revision identity qualified by repository scope.
/// </summary>
/// <remarks>Immutable and safe for concurrent reads. Authored text is retained without normalization.</remarks>
public sealed record RevisionReference
{
    /// <summary>
    /// Scope required when resolving the artifact.
    /// </summary>
    public RepositoryAdmissionScope Scope { get; }
    /// <summary>
    /// Opaque identity, distinct from the integrity digest.
    /// </summary>
    public RevisionId RevisionId { get; }

    /// <summary>
    /// Preserves supplied facts and rejects structurally incomplete input.
    /// </summary>
    /// <param name="scope">Scope required when resolving the artifact.</param>
    /// <param name="revisionId">Opaque identity, distinct from the integrity digest.</param>
    /// <exception cref="ArgumentException">A required value is absent or related source values disagree.</exception>
    public RevisionReference(RepositoryAdmissionScope scope, RevisionId revisionId)
    {
        Scope = scope ?? throw new ArgumentNullException(nameof(scope));
        RevisionId = revisionId ?? throw new ArgumentNullException(nameof(revisionId));

    }
}
