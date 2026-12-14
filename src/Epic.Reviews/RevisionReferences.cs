using Epic.Reviews.Domain;

namespace Epic.Reviews;

/// <summary>
/// Builds repository-qualified revision references from caller-supplied text.
/// </summary>
internal static class RevisionReferences
{
    /// <summary>
    /// Qualifies a revision identity by the repository key that scopes it.
    /// </summary>
    /// <param name="repositoryKey">Nonblank repository key.</param>
    /// <param name="revisionId">Nonblank revision identity.</param>
    /// <returns>The scoped reference.</returns>
    /// <exception cref="ReviewRuleException">Either text is null or blank.</exception>
    internal static RevisionReference For(string repositoryKey, string revisionId)
    {
        var scope = new RepositoryAdmissionScope(new RepositoryKey(repositoryKey));
        return new RevisionReference(scope, new RevisionId(revisionId));
    }
}
