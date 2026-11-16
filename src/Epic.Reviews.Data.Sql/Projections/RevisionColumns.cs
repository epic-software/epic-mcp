namespace Epic.Reviews.Data.Sql.Projections;

/// <summary>
/// Holds the part of an evidence revision that a summary shows, with the reporter taken from its stored document.
/// </summary>
/// <remarks>A query result, not a table. It never carries the content document or the report bytes.</remarks>
internal sealed class RevisionColumns
{
    /// <summary>
    /// The stored identity of the catalog repository that owns the revision.
    /// </summary>
    public required string RepositoryId { get; init; }

    /// <summary>
    /// The identity of the revision within its repository.
    /// </summary>
    public required string RevisionId { get; init; }

    /// <summary>
    /// The repository key of the revision reference.
    /// </summary>
    public required string RepositoryKey { get; init; }

    /// <summary>
    /// The title of the content.
    /// </summary>
    public required string Title { get; init; }

    /// <summary>
    /// The short description of the content.
    /// </summary>
    public required string Description { get; init; }

    /// <summary>
    /// The severity of the content as stored text.
    /// </summary>
    public required string Severity { get; init; }

    /// <summary>
    /// The display name of the reporter, read inside the stored document.
    /// Null when the revision names none.
    /// </summary>
    public string? ReporterName { get; init; }

    /// <summary>
    /// The initials of the reporter, read inside the stored document. Null when absent.
    /// </summary>
    public string? ReporterInitials { get; init; }

    /// <summary>
    /// The external subject of the reporter, read inside the stored document. Null when absent.
    /// </summary>
    public string? ReporterSubject { get; init; }
}
