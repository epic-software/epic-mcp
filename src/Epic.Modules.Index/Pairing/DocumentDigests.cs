using System.Collections.Concurrent;
using System.Security.Cryptography;
using Epic.Index;

namespace Epic.Modules.Index.Pairing;

/// <summary>
/// Keeps the digests that were found of the documents of one place, so that the content of a document is read once to
/// be compared and not for every comparison.
/// </summary>
/// <remarks>
/// <para>
/// A document does not change after its upload, so a digest that was found stays right. The digests are in memory and
/// live as long as the process. One instance is for one place: this PC, or the host that the installation is connected
/// to.
/// </para>
/// <para>
/// At most <see cref="MaximumKept"/> are kept. A further one starts the collection again. That costs reads and nothing
/// else, because a digest that is not kept is found again.
/// </para>
/// <para>Safe for concurrent use.</para>
/// </remarks>
internal sealed class DocumentDigests
{
    /// <summary>
    /// The most digests that are kept for one place.
    /// </summary>
    internal const int MaximumKept = 20_000;

    private const int DigestLength = SHA256.HashSizeInBytes * 2;

    private readonly ConcurrentDictionary<(IndexDestination Index, string DocumentId, long Size), string> _kept = new();

    /// <summary>
    /// Finds the digest of a document.
    /// </summary>
    /// <param name="index">The index that holds the document.</param>
    /// <param name="documentId">The ID of the document.</param>
    /// <param name="size">The size that the place lists for it, in bytes.</param>
    /// <returns>The digest as hexadecimal, or <see langword="null"/> when none is kept.</returns>
    internal string? Find(IndexDestination index, string documentId, long size) =>
        _kept.TryGetValue((index, documentId, size), out string? digest) ? digest : null;

    /// <summary>
    /// Keeps the digest of a document. A text that cannot be a SHA-256 digest, which a host can answer, is not kept.
    /// </summary>
    /// <param name="index">The index that holds the document.</param>
    /// <param name="documentId">The ID of the document.</param>
    /// <param name="size">The size of the document in bytes.</param>
    /// <param name="digest">The SHA-256 digest of its original bytes, as hexadecimal.</param>
    internal void Keep(IndexDestination index, string documentId, long size, string digest)
    {
        if (digest.Length != DigestLength)
        {
            return;
        }

        if (_kept.Count >= MaximumKept)
        {
            _kept.Clear();
        }

        _kept[(index, documentId, size)] = digest;
    }
}
