namespace Epic.Reviews.Data.Sql.Rows;

/// <summary>
/// Stores one immutable evidence revision with the summary columns that list queries read.
/// </summary>
/// <remarks>The title, description, severity and repository key repeat what the content document holds, so lists need not parse it.</remarks>
internal sealed class ContentRevisionRow
{
    /// <summary>
    /// The stored identity of the catalog repository that owns the revision. First part of the key.
    /// </summary>
    public required string RepositoryId { get; init; }

    /// <summary>
    /// The identity of the revision within its repository. Second part of the key.
    /// </summary>
    public required string RevisionId { get; init; }

    /// <summary>
    /// The stored document of the revision reference.
    /// </summary>
    public required string ReferenceJson { get; init; }

    /// <summary>
    /// The version of the evidence schema the content was written under. Greater than zero.
    /// </summary>
    public required int EvidenceSchemaVersion { get; init; }

    /// <summary>
    /// The stored document of the evidence content.
    /// </summary>
    public required string ContentJson { get; init; }

    /// <summary>
    /// Opaque block metadata, kept exactly as supplied, or null when there is none.
    /// </summary>
    public string? BlockMetadata { get; init; }

    /// <summary>
    /// The SHA-256 digest of the revision as 64 lowercase hexadecimal characters.
    /// A read verifies it.
    /// </summary>
    public required string DigestSha256 { get; init; }

    /// <summary>
    /// The repository key of the revision reference, repeated for list queries.
    /// </summary>
    public required string RepositoryKey { get; init; }

    /// <summary>
    /// The severity of the content, repeated for list queries.
    /// </summary>
    public required string Severity { get; init; }

    /// <summary>
    /// The short description of the content, repeated for list queries.
    /// </summary>
    public required string ShortDescription { get; init; }

    /// <summary>
    /// The title of the content, repeated for list queries.
    /// </summary>
    public required string Title { get; init; }

    /// <summary>
    /// The report of the revision as bytes.
    /// </summary>
    public required byte[] ReportBytes { get; init; }
}
