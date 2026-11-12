namespace Epic.Labs.Index.Contracts.Dossiers;

/// <summary>
/// Keeps destination operations stable for callers without loading the Index module.
/// </summary>
public static class WorkItemDossierHandoff
{
    /// <summary>
    /// Identifies the destination lookup operation.
    /// </summary>
    public const string CatalogToolName = "index_catalog";

    /// <summary>
    /// Identifies the operation that admits a completed dossier.
    /// </summary>
    public const string SaveToolName = "index_work_item_dossier_save";

    /// <summary>
    /// Identifies the permission needed to locate a dossier destination.
    /// </summary>
    public const string CatalogAction = "index.read";

    /// <summary>
    /// Identifies the permission needed to persist a dossier.
    /// </summary>
    public const string SaveAction = "index.write";
}
