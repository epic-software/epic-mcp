namespace Epic.Index.Domain;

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
        if (id == Guid.Empty)
        {
            throw new ArgumentException("A dossier ID is required.", nameof(id));
        }
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ArgumentNullException.ThrowIfNull(description);
        ArgumentNullException.ThrowIfNull(executiveSummary);
        if (string.IsNullOrWhiteSpace(executiveSummary))
        {
            throw new ArgumentException("An executive summary is required.", nameof(executiveSummary));
        }
        Id = id;
        Title = title;
        Description = description;
        ExecutiveSummary = executiveSummary.Trim();
    }

    /// <summary>
    /// Admits an editor-reserved identity without exposing unchecked construction.
    /// </summary>
    /// <exception cref="ArgumentNullException">A required metadata string is null.</exception>
    /// <exception cref="ArgumentException">The identity, title or summary is invalid.</exception>
    public static Dossier Create(Guid id, string title, string description, string executiveSummary) =>
        new(id, title, description, executiveSummary);

    /// <summary>
    /// Freezes pages, evidence and navigation only after their shared invariants hold.
    /// </summary>
    /// <exception cref="ArgumentNullException">A required page or sequence is null.</exception>
    /// <exception cref="ArgumentException">Identities, page hierarchy, claim reuse or source membership are invalid.</exception>
    public DossierRevision Compose(Guid revisionId, Guid? expectedRevisionId, DossierPage mainPage,
        IEnumerable<DossierPageLink> subpages, IEnumerable<DocumentId> sourceIds,
        IEnumerable<StatementRevision> statements, DateTimeOffset createdAt) =>
        new(this, revisionId, expectedRevisionId, mainPage, subpages, sourceIds, statements, createdAt);

    /// <summary>
    /// Changes the collection's metadata while preserving membership.
    /// </summary>
    /// <param name="title">A nonblank title, retained without trimming.</param>
    /// <param name="description">A non-null description; an empty value is allowed.</param>
    /// <param name="executiveSummary">A nonblank summary, trimmed before storage.</param>
    /// <returns>A new dossier with the same identity. The receiver is unchanged.</returns>
    /// <exception cref="ArgumentNullException">The title, description or executive summary is null.</exception>
    /// <exception cref="ArgumentException">The title or executive summary is blank.</exception>
    public Dossier Edit(string title, string description, string executiveSummary) => new(Id, title, description, executiveSummary);

    /// <summary>
    /// Derives the record count from a complete set of visible recordings.
    /// </summary>
    /// <param name="recordings">The recordings to enumerate once; entries must be non-null.</param>
    /// <returns>The number of distinct recording identities belonging to this dossier in the supplied set.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="recordings"/> is null.</exception>
    /// <exception cref="ArgumentException">A recording entry is null.</exception>
    public int CountRecordings(IEnumerable<Recording> recordings)
    {
        ArgumentNullException.ThrowIfNull(recordings);
        return recordings.Select(recording => recording ??
                throw new ArgumentException("Recordings cannot contain null entries.", nameof(recordings)))
            .Where(recording => recording.DossierId == Id)
            .DistinctBy(recording => recording.Id)
            .Count();
    }
}
