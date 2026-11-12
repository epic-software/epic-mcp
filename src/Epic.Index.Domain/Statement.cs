using System.Collections.Immutable;

namespace Epic.Index.Domain;

/// <summary>
/// Gives a reusable claim one identity while its wording and evidence evolve together.
/// </summary>
public sealed class Statement
{
    /// <summary>
    /// Identifies the claim across edits and uses.
    /// </summary>
    public Guid Id => CurrentRevision.StatementId;

    /// <summary>
    /// Limits where the statement can be embedded.
    /// </summary>
    public Guid DossierId => CurrentRevision.DossierId;

    /// <summary>
    /// Records when the claim was first saved.
    /// </summary>
    public DateTimeOffset CreatedAt => Revisions[0].CreatedAt;

    /// <summary>
    /// Retains past wording and evidence for recordings that pin a revision.
    /// </summary>
    public ImmutableList<StatementRevision> Revisions { get; }

    /// <summary>
    /// Supplies the version to use for a new embed.
    /// </summary>
    public StatementRevision CurrentRevision => Revisions[^1];

    private Statement(ImmutableList<StatementRevision> revisions) => Revisions = revisions;

    /// <summary>
    /// Registers the first wording and its source evidence in a dossier.
    /// </summary>
    /// <param name="dossier">The non-null dossier that scopes reuse of this claim.</param>
    /// <param name="content">Nonblank claim Markdown, retained verbatim.</param>
    /// <param name="sourceReferences">A non-null sequence without null entries; an empty sequence is allowed.</param>
    /// <param name="createdAt">The caller-supplied save time, including its UTC offset.</param>
    /// <returns>A new statement with its first revision and a snapshot of the supplied sources.</returns>
    /// <exception cref="ArgumentNullException">The dossier, content or source sequence is null.</exception>
    /// <exception cref="ArgumentException">The content is blank or a source entry is null.</exception>
    public static Statement Create(Dossier dossier, string content, IEnumerable<SourceReference> sourceReferences,
        DateTimeOffset createdAt)
    {
        ArgumentNullException.ThrowIfNull(dossier);
        var revision = new StatementRevision(dossier.Id, Guid.NewGuid(), content, sourceReferences, createdAt);
        return new Statement([revision]);
    }

    /// <summary>
    /// Saves revised wording and the complete source list as a new version.
    /// </summary>
    /// <param name="content">Nonblank claim Markdown, retained verbatim.</param>
    /// <param name="sourceReferences">The complete replacement source list, without null entries; empty is allowed.</param>
    /// <param name="createdAt">The caller-supplied save time. Monotonic ordering is not enforced.</param>
    /// <returns>A new statement with the same identity and an appended revision. Existing revisions remain unchanged.</returns>
    /// <exception cref="ArgumentNullException">The content or source sequence is null.</exception>
    /// <exception cref="ArgumentException">The content is blank or a source entry is null.</exception>
    public Statement Revise(string content, IEnumerable<SourceReference> sourceReferences, DateTimeOffset createdAt)
    {
        var revision = new StatementRevision(DossierId, Id, content, sourceReferences, createdAt);
        return new Statement(Revisions.Add(revision));
    }
}
