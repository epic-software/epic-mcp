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
    /// Gives readers the conclusions before they choose which pages to read.
    /// </summary>
    public string ExecutiveSummary { get; }

    /// <summary>
    /// Opens an empty collection with its own identity.
    /// </summary>
    internal Dossier(string title, string description, string executiveSummary)
        : this(Guid.NewGuid(), title, description, executiveSummary)
    {
    }

    /// <summary>
    /// Validates a dossier whose identity was reserved by the editor.
    /// </summary>
    internal Dossier(Guid id, string title, string description, string executiveSummary)
    {
        if (id == Guid.Empty) throw new ArgumentException("A dossier ID is required.", nameof(id));
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ArgumentNullException.ThrowIfNull(description);
        if (string.IsNullOrWhiteSpace(executiveSummary)) throw new ArgumentException("An executive summary is required.", nameof(executiveSummary));
        Id = id;
        Title = title;
        Description = description;
        ExecutiveSummary = executiveSummary.Trim();
    }

    /// <summary>
    /// Changes the collection's metadata while preserving membership.
    /// </summary>
    public Dossier Edit(string title, string description, string executiveSummary) => new(Id, title, description, executiveSummary);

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
