namespace Epic.Reviews.Data.Sql.Rows;

/// <summary>
/// Stores one annotation of a Finding at its authored position.
/// </summary>
internal sealed class FindingNoteRow
{
    public required string FindingId { get; init; }

    public required string NoteId { get; init; }

    public required int Ordinal { get; init; }

    public required string Body { get; init; }

    public required DateTimeOffset CreatedAt { get; init; }

    public required DateTimeOffset UpdatedAt { get; init; }

    public string? PlacementJson { get; init; }
}
