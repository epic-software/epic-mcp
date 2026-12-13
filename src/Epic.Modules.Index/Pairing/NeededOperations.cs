using Epic.Index;

namespace Epic.Modules.Index.Pairing;

/// <summary>
/// Names the operations that a publish or a fetch needs of the host, and asks the host for them before a run begins.
/// </summary>
/// <remarks>
/// <para>
/// Not every host offers every operation (<see cref="IIndexOffer"/>). A run that learns so halfway has already written:
/// a publish leaves an index without its documents on the host, and a fetch an empty one on this PC. So a host that does
/// not offer one of them gets no part of the run. Nothing is written, and no leave for a write is asked.
/// </para>
/// <para>
/// The operations follow from what the run would carry, so a host that cannot save a dossier still takes a folder and a
/// document.
/// </para>
/// </remarks>
internal static class NeededOperations
{
    /// <summary>
    /// Names what a publish needs.
    /// </summary>
    /// <param name="wouldSend">What the publish would send.</param>
    /// <returns>
    /// The operation for each kind of thing, and the list of the dossiers of an index. Every comparison reads that list,
    /// so on a host without it an index that a publish made could not be compared again. Empty when nothing would be sent.
    /// </returns>
    internal static IReadOnlyList<string> OfPublish(IReadOnlyList<TransferStep> wouldSend)
    {
        ArgumentNullException.ThrowIfNull(wouldSend);
        return wouldSend.Count == 0
            ? []
            : [IndexContractOperations.ListDossiers, .. wouldSend.Select(step => step.Kind).Distinct().Select(ToSend)];
    }

    /// <summary>
    /// Names what a fetch needs.
    /// </summary>
    /// <param name="comparison">The comparison the fetch carries out.</param>
    /// <param name="takeHost">Whether the version of the host is taken of a dossier that changed in both places.</param>
    /// <returns>The read of an original and the read of a draft, as far as the fetch would bring a document or a dossier.</returns>
    internal static IReadOnlyList<string> OfFetch(IndexComparison comparison, bool takeHost)
    {
        ArgumentNullException.ThrowIfNull(comparison);
        List<string> needed = [];
        if (comparison.Things.Any(thing => thing is { Kind: PairedKind.Document, State: PairedState.OnlyOnHost }))
        {
            needed.Add(IndexContractOperations.ReadDocumentOriginal);
        }

        if (comparison.Things.Any(thing => thing.Kind == PairedKind.Dossier
            && (thing.State is PairedState.OnlyOnHost or PairedState.HostAhead || (takeHost && thing.State == PairedState.ChangedInBoth))))
        {
            needed.Add(IndexContractOperations.ReadDossierDraft);
        }

        return needed;
    }

    /// <summary>
    /// Lets a run through when the host offers everything it needs.
    /// </summary>
    /// <param name="host">The Index operations over the host. A storage that does not state what it offers offers everything.</param>
    /// <param name="operations">The operations, by their names in <see cref="IndexContractOperations"/>.</param>
    /// <param name="cancellationToken">Cancels the question.</param>
    /// <returns>A task that completes when the host offers them all.</returns>
    /// <exception cref="Epic.Index.Domain.IndexRuleException">The host does not offer one of them.</exception>
    /// <exception cref="IndexStorageException">The host could not be asked.</exception>
    internal static async Task RequireAsync(IndexOperations host, IReadOnlyList<string> operations, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(operations);
        if (host.Dossiers is not IIndexOffer offer)
        {
            return;
        }

        foreach (string operation in operations)
        {
            await offer.RequireAsync(operation, cancellationToken);
        }
    }

    private static string ToSend(PairedKind kind) => kind switch
    {
        PairedKind.Index => IndexContractOperations.CreateIndex,
        PairedKind.Folder => IndexContractOperations.CreateFolder,
        PairedKind.Document => IndexContractOperations.AdmitDocument,
        _ => IndexContractOperations.SaveDossier
    };
}
