using Epic.Index.Domain;

namespace Epic.Index;

/// <summary>
/// Says how one page of a saved composition is pinned.
/// </summary>
/// <param name="Page">The admitted page.</param>
/// <param name="IsNewPage">True when no dossier of the workspace has the page yet, so the save keeps the page itself.</param>
/// <param name="RetainedRevisionId">
/// The retained page revision that holds exactly this content, or null when the save keeps a new revision of the page.
/// </param>
public sealed record DossierPagePin(DossierPage Page, bool IsNewPage, Guid? RetainedRevisionId);
