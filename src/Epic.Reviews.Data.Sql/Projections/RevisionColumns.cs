namespace Epic.Reviews.Data.Sql.Projections;

/// <summary>
/// Holds the part of an evidence revision that a summary shows, with the reporter taken from its stored document.
/// </summary>
/// <remarks>A query result, not a table. It never carries the content document or the report bytes.</remarks>
internal sealed class RevisionColumns
{
    public required string RepositoryId { get; init; }

    public required string RevisionId { get; init; }

    public required string RepositoryKey { get; init; }

    public required string Title { get; init; }

    public required string Description { get; init; }

    public required string Severity { get; init; }

    public string? ReporterName { get; init; }

    public string? ReporterInitials { get; init; }

    public string? ReporterSubject { get; init; }
}
