namespace Epic.Reviews.Data.Sql.Rows;

/// <summary>
/// Stores one immutable evidence revision with the summary columns that list queries read.
/// </summary>
/// <remarks>The title, description, severity and repository key repeat what the content document holds, so lists need not parse it.</remarks>
internal sealed class ContentRevisionRow
{
    public required string RepositoryId { get; init; }

    public required string RevisionId { get; init; }

    public required string ReferenceJson { get; init; }

    public required int EvidenceSchemaVersion { get; init; }

    public required string ContentJson { get; init; }

    public string? BlockMetadata { get; init; }

    public required string DigestSha256 { get; init; }

    public required string RepositoryKey { get; init; }

    public required string Severity { get; init; }

    public required string ShortDescription { get; init; }

    public required string Title { get; init; }

    public required byte[] ReportBytes { get; init; }
}
