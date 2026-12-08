namespace Epic.Index.Domain;

/// <summary>
/// Keeps pages and pinned evidence in the same dossier scope.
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
            throw new IndexRuleException("A dossier ID is required.", nameof(id));
        }
        IndexRuleException.RequireText(title);
        ArgumentNullException.ThrowIfNull(description);
        ArgumentNullException.ThrowIfNull(executiveSummary);
        if (string.IsNullOrWhiteSpace(executiveSummary))
        {
            throw new IndexRuleException("An executive summary is required.", nameof(executiveSummary));
        }
        Id = id;
        Title = title;
        Description = description;
        ExecutiveSummary = executiveSummary.Trim();
    }

    /// <summary>
    /// Admits an editor-reserved identity without exposing unchecked construction.
    /// </summary>
    /// <exception cref="ArgumentNullException">The description or executive summary is null.</exception>
    /// <exception cref="IndexRuleException">The identity, title or summary is invalid.</exception>
    public static Dossier Create(Guid id, string title, string description, string executiveSummary) =>
        new(id, title, description, executiveSummary);

    /// <summary>
    /// Freezes pages, evidence and navigation only after their shared invariants hold.
    /// </summary>
    /// <exception cref="ArgumentNullException">A required page or sequence is null.</exception>
    /// <exception cref="IndexRuleException">Identities, page hierarchy, claim reuse or source membership are invalid.</exception>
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
    /// <exception cref="ArgumentNullException">The description or executive summary is null.</exception>
    /// <exception cref="IndexRuleException">The title is missing or blank, or the executive summary is blank.</exception>
    public Dossier Edit(string title, string description, string executiveSummary) => new(Id, title, description, executiveSummary);
}
