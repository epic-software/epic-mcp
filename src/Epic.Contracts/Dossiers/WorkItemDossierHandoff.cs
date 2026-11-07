namespace Epic.Contracts.Dossiers;

/// <summary>
/// Keeps the wire names used by the agent handoff in one feature contract.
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
}
