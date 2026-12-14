using System.Security.Cryptography;

namespace Epic.Index.Pairing;

/// <summary>
/// Reads from one place what a comparison is computed from. It writes nothing.
/// </summary>
/// <remarks>
/// One instance serves one comparison: it reads the sources of a dossier once. It is not safe for concurrent use.
/// </remarks>
/// <param name="place">The place: this PC or the host.</param>
internal sealed class PlaceReader(IPlaceReads place)
{
    private readonly Dictionary<Guid, IReadOnlyList<string>> _sources = [];
    private readonly Dictionary<string, (long Size, string? Digest)> _digests = new(StringComparer.Ordinal);

    /// <summary>
    /// Lists what the place holds of an index.
    /// </summary>
    /// <param name="index">The workspace ID and the short key.</param>
    /// <param name="cancellationToken">Cancels the reads.</param>
    /// <returns>
    /// The folders, the documents and the dossiers of the index, or a listing without an index when the catalog of the
    /// place does not list it.
    /// </returns>
    internal async Task<PlaceListing> ListAsync(IndexDestination index, CancellationToken cancellationToken)
    {
        IndexCatalog catalog = await place.CatalogAsync(cancellationToken);
        bool workspace = catalog.Workspaces.Any(listed => listed.Id == index.WorkspaceId);
        IndexEntry? entry = catalog.Indexes.FirstOrDefault(listed =>
            listed.WorkspaceId == index.WorkspaceId && string.Equals(listed.ShortKey, index.ShortKey, StringComparison.Ordinal));
        if (entry is null)
        {
            return PlaceListing.WithoutIndex(workspace);
        }

        IndexSources sources = await place.SourcesAsync(index.WorkspaceId, index.ShortKey, cancellationToken);
        IReadOnlyList<DossierEntry> dossiers =
            await place.ListDossiersAsync(index.WorkspaceId, index.ShortKey, cancellationToken);
        return new(workspace, entry, sources.Folders, sources.Documents, dossiers);
    }

    /// <summary>
    /// Reads membership in one batch where supported. The current HTTP contract offers individual revisions.
    /// </summary>
    internal async Task<IReadOnlySet<DossierVersion>> RetainedAsync(IndexDestination index, DossierVersion[] versions,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (versions.Length > 0 && place.RevisionLookup is { } lookup)
        {
            return await lookup.RetainedAsync(index, versions, cancellationToken).ConfigureAwait(false);
        }

        var retained = new HashSet<DossierVersion>();
        foreach (DossierVersion version in versions)
        {
            if (await HoldsAsync(index, version.DossierId, version.RevisionId, cancellationToken).ConfigureAwait(false))
            {
                retained.Add(version);
            }
        }

        return retained;
    }

    /// <summary>
    /// Asks whether the place holds a revision of a dossier, as its newest or as an earlier one.
    /// </summary>
    /// <param name="index">The workspace ID and the short key.</param>
    /// <param name="dossierId">The ID of the dossier.</param>
    /// <param name="revisionId">The ID of the revision.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns><see langword="true"/> when the place holds the revision.</returns>
    private async Task<bool> HoldsAsync(IndexDestination index, Guid dossierId, Guid revisionId, CancellationToken cancellationToken)
    {
        try
        {
            await place.ReadDossierAsync(index.WorkspaceId, index.ShortKey, dossierId, revisionId, cancellationToken);
            return true;
        }
        catch (IndexNotFoundException)
        {
            return false;
        }
    }

    /// <summary>
    /// Reads the IDs of the documents that a dossier names as sources, in the revision that the place listed.
    /// </summary>
    /// <remarks>
    /// The revision is named in the read. A newer one that was saved since the listing has other sources, and a run
    /// leaves a dossier whose newest revision is not the one that was compared. The digest that the place states of
    /// each source is kept.
    /// </remarks>
    /// <param name="index">The workspace ID and the short key.</param>
    /// <param name="dossier">The dossier as the place lists it, or <see langword="null"/> when the place does not hold it.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The document IDs; empty for a dossier that the place does not hold.</returns>
    internal async Task<IReadOnlyList<string>> SourceIdsOfAsync(IndexDestination index, DossierEntry? dossier, CancellationToken cancellationToken)
    {
        if (dossier is null)
        {
            return [];
        }

        if (_sources.TryGetValue(dossier.Id, out IReadOnlyList<string>? known))
        {
            return known;
        }

        DossierRead saved =
            await place.ReadDossierAsync(index.WorkspaceId, index.ShortKey, dossier.Id, dossier.RevisionId, cancellationToken);
        foreach (DossierSource source in saved.Sources)
        {
            if (source.Digest.Length == SHA256.HashSizeInBytes * 2 && source.Digest.All(char.IsAsciiHexDigit))
            {
                (long Size, string Digest) evidence = (source.Size, source.Digest.ToUpperInvariant());
                // Two pinned revisions cannot legitimately disagree about the same immutable document.
                if (!_digests.TryAdd(source.Id, evidence) && _digests[source.Id] != evidence)
                {
                    _digests[source.Id] = (source.Size, null);
                }
            }
        }

        IReadOnlyList<string> sources = [.. saved.Sources.Select(source => source.Id)];
        _sources.Add(dossier.Id, sources);
        return sources;
    }

    /// <summary>
    /// Checks the received bytes against any digest supplied by a pinned dossier before occupying the local ID.
    /// </summary>
    internal bool MatchesSources(string id, ReadOnlySpan<byte> bytes) =>
        !_digests.TryGetValue(id, out (long Size, string? Digest) known)
        || (known.Size == bytes.Length && string.Equals(known.Digest, IndexRequestFingerprint.Digest(bytes), StringComparison.Ordinal));

    /// <summary>
    /// Gets the digest of a document, and computes it from the original bytes when it was not found before.
    /// </summary>
    /// <param name="index">The workspace ID and the short key.</param>
    /// <param name="document">The document as the place lists it.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>
    /// The SHA-256 digest of its original bytes as hexadecimal, or <see langword="null"/> when the place gave another
    /// number of bytes than it lists. Such an original is not the whole document, so its digest says nothing.
    /// </returns>
    internal async Task<string?> DigestOfAsync(IndexDestination index, IndexDocument document, CancellationToken cancellationToken)
    {
        if (_digests.TryGetValue(document.Id, out (long Size, string? Digest) known))
        {
            return known.Size == document.Size ? known.Digest : null;
        }

        byte[] bytes = await place.ReadOriginalAsync(index.WorkspaceId, index.ShortKey, document.Id, cancellationToken);
        if (bytes.Length != document.Size)
        {
            return null;
        }

        string digest = IndexRequestFingerprint.Digest(bytes);
        _digests.Add(document.Id, (document.Size, digest));
        return digest;
    }
}
