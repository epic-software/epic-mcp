namespace Epic.Contracts.Dossiers;

/// <summary>
/// Keeps the tool names and permissions used by the agent handoff in one feature contract.
/// </summary>
public static class WorkItemDossierHandoff
{
    /// <summary>
    /// Identifies the source evidence operation.
    /// </summary>
    public const string OpenToolName = "open_work_item";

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
