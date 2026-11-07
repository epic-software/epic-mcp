namespace Epic.Labs.Index.Domain;

/// <summary>
/// Sets the scope in which recordings can reuse statements.
/// </summary>
public sealed class Dossier
{
    /// <summary>
    /// Keeps membership stable when dossier metadata changes.
    /// </summary>
    public Guid Id { get; }

    /// <summary>
    /// Names the collection in the index.
    /// </summary>
    public string Title { get; }

    /// <summary>
    /// Describes what belongs in the collection.
    /// </summary>
    public string Description { get; }

    /// <summary>
    /// Opens an empty collection with its own identity.
    /// </summary>
    internal Dossier(string title, string description)
        : this(Guid.NewGuid(), title, description)
    {
    }

    private Dossier(Guid id, string title, string description)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ArgumentNullException.ThrowIfNull(description);
        Id = id;
        Title = title;
        Description = description;
    }

    /// <summary>
    /// Changes the collection's metadata while preserving membership.
    /// </summary>
    public Dossier Edit(string title, string description) => new(Id, title, description);

    /// <summary>
    /// Derives the record count from a complete set of visible recordings.
    /// </summary>
    public int CountRecordings(IEnumerable<Recording> recordings)
    {
        ArgumentNullException.ThrowIfNull(recordings);
        return recordings.Where(recording => recording.DossierId == Id)
            .DistinctBy(recording => recording.Id)
            .Count();
    }
}
