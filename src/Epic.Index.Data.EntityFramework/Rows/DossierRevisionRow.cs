namespace Epic.Index.Data.EntityFramework.Rows;

/// <summary>
/// Pins a complete composition and replay hash; a null timestamp preserves older rows without recorded times.
/// </summary>
internal sealed class DossierRevisionRow
{
    /// <summary>
    /// The storage identity used by links and sources.
    /// </summary>
    public required Guid RevisionRowId { get; init; }

    /// <summary>
    /// The caller's revision identity within the owning workspace.
    /// </summary>
    public required Guid RevisionId { get; init; }

    /// <summary>
    /// The dossier this is a revision of.
    /// </summary>
    public required Guid DossierRowId { get; init; }

    /// <summary>
    /// Scopes the caller's revision ID to the same workspace as its dossier.
    /// </summary>
    public required Guid WorkspaceId { get; init; }

    /// <summary>
    /// The page revision the composition pins as its entry page.
    /// </summary>
    public required Guid MainRecordingRevisionId { get; init; }

    /// <summary>
    /// The place of the composition among the revisions of its dossier, starting at 1.
    /// </summary>
    public required int Sequence { get; init; }

    /// <summary>
    /// The title of the dossier in this revision.
    /// </summary>
    public required string Title { get; init; }

    /// <summary>
    /// The description of the dossier in this revision.
    /// </summary>
    public required string Description { get; init; }

    /// <summary>
    /// The executive summary of the dossier in this revision.
    /// </summary>
    public required string ExecutiveSummary { get; init; }

    /// <summary>
    /// The hash of the request that saved the composition. A replay must carry the same one.
    /// </summary>
    public required string RequestHash { get; init; }

    /// <summary>
    /// The time of the save, or null on a row that was saved before the time was recorded.
    /// </summary>
    public required DateTimeOffset? CreatedAtUtc { get; init; }

    /// <summary>
    /// The account that saved the revision, or null when the host knew none.
    /// </summary>
    public required string? CreatedBy { get; init; }

    /// <summary>
    /// The dossier this is a revision of. For queries only: a row that a query returns does not carry it.
    /// </summary>
    public DossierRow Dossier { get; init; } = null!;

    /// <summary>
    /// The page revision that is the entry page. For queries only: a row that a query returns does not carry it.
    /// </summary>
    public DossierRecordingRevisionRow MainPage { get; init; } = null!;
}
