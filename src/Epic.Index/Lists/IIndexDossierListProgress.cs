namespace Epic.Index.Lists;

/// <summary>
/// Lets a caller follow the read of the dossiers of an index, for a storage that gives that list in pages.
/// </summary>
/// <remarks>
/// A storage implements it beside <see cref="IIndexDossiers"/>. A caller that holds an <see cref="IIndexDossiers"/>
/// asks whether it is one of these, and calls <see cref="IIndexDossiers.ListDossiersAsync"/> when it is not.
/// </remarks>
public interface IIndexDossierListProgress
{
    /// <summary>
    /// Lists current dossier metadata without loading authored page bodies, and reports after every page.
    /// </summary>
    /// <param name="workspaceId">The workspace that owns the index.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="progress">Is told after every page how far the read has come, or <see langword="null"/> when nobody follows it.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>One entry per dossier, by title.</returns>
    Task<IReadOnlyList<DossierEntry>> ListDossiersAsync(Guid workspaceId, string shortKey, IProgress<IndexListProgress>? progress,
        CancellationToken cancellationToken);
}
