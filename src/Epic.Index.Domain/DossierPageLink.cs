namespace Epic.Index.Domain;

/// <summary>
/// Keeps navigation guidance and parent membership with the page selected by a composition.
/// </summary>
public sealed class DossierPageLink
{
    /// <summary>
    /// Retains the exact authored page admitted with this link.
    /// </summary>
    public DossierPage Page { get; }

    /// <summary>
    /// Normalizes guidance before a composition is hashed.
    /// </summary>
    public string WhenToRead { get; }

    /// <summary>
    /// Names the parent page, with null denoting the dossier root.
    /// </summary>
    public Guid? ParentPageId { get; }

    /// <summary>
    /// Freezes a navigation proposal for validation by its dossier.
    /// </summary>
    /// <exception cref="ArgumentNullException">The page is null.</exception>
    public DossierPageLink(DossierPage page, string? whenToRead = null, Guid? parentPageId = null)
    {
        ArgumentNullException.ThrowIfNull(page);
        Page = page;
        WhenToRead = whenToRead?.Trim() ?? string.Empty;
        ParentPageId = parentPageId;
    }
}
