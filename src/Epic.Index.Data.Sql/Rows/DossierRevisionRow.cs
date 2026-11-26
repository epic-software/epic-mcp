namespace Epic.Index.Data.Sql.Rows;

/// <summary>
/// Pins a complete composition and replay hash; a null timestamp preserves older rows without recorded times.
/// </summary>
internal sealed class DossierRevisionRow
{
    /// <summary>
    /// The identity of the saved composition.
    /// </summary>
    public required Guid RevisionId { get; init; }

    /// <summary>
    /// The dossier this is a revision of.
    /// </summary>
    public required Guid DossierId { get; init; }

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
    /// The dossier this is a revision of. For queries only: a row that a query returns does not carry it.
    /// </summary>
    public DossierRow Dossier { get; init; } = null!;

    /// <summary>
    /// The page revision that is the entry page. For queries only: a row that a query returns does not carry it.
    /// </summary>
    public DossierRecordingRevisionRow MainPage { get; init; } = null!;
}
