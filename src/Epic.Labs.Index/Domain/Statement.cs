using System.Collections.Immutable;

namespace Epic.Labs.Index.Domain;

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
    public Statement Revise(string content, IEnumerable<SourceReference> sourceReferences, DateTimeOffset createdAt)
    {
        var revision = new StatementRevision(DossierId, Id, content, sourceReferences, createdAt);
        return new Statement(Revisions.Add(revision));
    }
}
