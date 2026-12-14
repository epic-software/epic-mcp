using Epic.Index.Domain;

namespace Epic.Index;

/// <summary>
/// Names everything one save of a dossier keeps, after the use case decided it.
/// </summary>
/// <param name="Revision">The admitted composition.</param>
/// <param name="Head">The current revision of the dossier, or null when the save makes the dossier.</param>
/// <param name="RequestHash">The hash of the request that saves the composition.</param>
/// <param name="NewStatements">The statement revisions the dossier does not retain yet.</param>
/// <param name="MainPage">How the entry page is pinned.</param>
/// <param name="Subpages">How each subpage is pinned, in the order of the links of <paramref name="Revision"/>.</param>
public sealed record DossierRevisionPlan(DossierRevision Revision, ISavedDossier? Head, string RequestHash,
    IReadOnlyList<StatementRevision> NewStatements, DossierPagePin MainPage, IReadOnlyList<DossierPagePin> Subpages)
{
    /// <summary>
    /// The place of the new revision among the revisions of its dossier, starting at 1.
    /// </summary>
    public int Sequence => (Head?.Sequence ?? 0) + 1;
}
