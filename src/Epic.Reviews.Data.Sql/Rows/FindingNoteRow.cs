namespace Epic.Reviews.Data.Sql.Rows;

/// <summary>
/// Stores one annotation of a Finding at its authored position.
/// </summary>
internal sealed class FindingNoteRow
{
    /// <summary>
    /// The identity of the Finding the note belongs to. First part of the key.
    /// </summary>
    public required string FindingId { get; init; }

    /// <summary>
    /// The identity of the note within its Finding. Second part of the key.
    /// </summary>
    public required string NoteId { get; init; }

    /// <summary>
    /// The position of the note among the notes of its Finding, counted from zero.
    /// </summary>
    public required int Ordinal { get; init; }

    /// <summary>
    /// The text of the note.
    /// </summary>
    public required string Body { get; init; }

    /// <summary>
    /// The time the note was created.
    /// </summary>
    public required DateTimeOffset CreatedAt { get; init; }

    /// <summary>
    /// The time the note was last changed.
    /// </summary>
    public required DateTimeOffset UpdatedAt { get; init; }

    /// <summary>
    /// The stored document of the code reference the note is placed at,
    /// or null for a note without one.
    /// </summary>
    public string? PlacementJson { get; init; }
}
