namespace Epic.Index.Data.EntityFramework.Rows;

/// <summary>
/// Retains one claim revision and its serialized captured source passages.
/// </summary>
internal sealed class DossierStatementRevisionRow
{
    /// <summary>
    /// The dossier that owns the statement.
    /// </summary>
    public required Guid DossierRowId { get; init; }

    /// <summary>
    /// The identity of this revision of the statement.
    /// </summary>
    public required Guid StatementRevisionId { get; init; }

    /// <summary>
    /// The statement this is a revision of.
    /// </summary>
    public required Guid StatementId { get; init; }

    /// <summary>
    /// The wording of the statement.
    /// </summary>
    public required string Markdown { get; init; }

    /// <summary>
    /// The captured sources of the statement, as a stored document.
    /// </summary>
    public required string Sources { get; init; }

    /// <summary>
    /// The time of the save that created the revision.
    /// </summary>
    public required DateTimeOffset CreatedAtUtc { get; init; }
}
