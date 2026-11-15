using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace Epic.Reviews.Domain.Base;

/// <summary>
/// Pins immutable authored evidence and exact report bytes independently of Flag and Finding lifecycles.
/// </summary>
/// <remarks>
/// Safe for concurrent reads. Construction copies and hashes O(n) bytes. No I/O, authorization, clocks or cancellation are involved.
/// The digest hashes length-prefixed canonical envelope version 1 and exact report bytes. The envelope
/// includes repository scope, schema version, content and block metadata, but excludes the revision ID.
/// Identical content can therefore be reused under another revision ID within the same repository.
/// <see cref="CanonicalEnvelope"/> writes the envelope explicitly, so renaming or reordering domain
/// properties cannot change a stored digest.
/// </remarks>
public sealed class ConcernContentRevision
{
#pragma warning disable IDE1006 // EF Core binds this field-only property by its exact name; renaming it needs a model snapshot change.
    private readonly byte[] reportBytes;
#pragma warning restore IDE1006
    private readonly byte[] _canonicalEnvelope;
    private static readonly UTF8Encoding s_strictUtf8 = new(false, true);

    /// <summary>
    /// Qualifies opaque artifact identity by repository.
    /// </summary>
    public RevisionReference Reference { get; }
    /// <summary>
    /// Retains the caller's positive evidence schema version separately from canonical envelope version 1.
    /// </summary>
    public int SchemaVersion { get; }
    /// <summary>
    /// Exposes immutable authored evidence without embedding workflow state.
    /// </summary>
    public ConcernContent Content { get; }
    /// <summary>
    /// Retains opaque block metadata exactly; no block layout or parser is inferred.
    /// </summary>
    public string? BlockMetadata { get; }
    /// <summary>
    /// Exposes lowercase SHA-256 integrity text; it is neither identity nor authorization.
    /// </summary>
    public string Digest { get; }

    private ConcernContentRevision()
    {
        Reference = null!; Content = null!; Digest = null!;
        reportBytes = []; _canonicalEnvelope = [];
    }

    /// <summary>
    /// Snapshots evidence without silently normalizing report bytes.
    /// </summary>
    /// <param name="reference">Repository-qualified artifact identity.</param>
    /// <param name="schemaVersion">Positive caller schema version; no maximum is imposed.</param>
    /// <param name="content">Immutable authored content, excluding decisions and publication.</param>
    /// <param name="reportBytes">Exact valid UTF-8 bytes. Every CR or LF must be part of CRLF. Empty reports are allowed.</param>
    /// <param name="blockMetadata">Optional opaque exact block metadata; null and empty remain distinct.</param>
    /// <exception cref="ArgumentNullException">The reference, content or report byte array is null.</exception>
    /// <exception cref="ArgumentException">UTF-8 is invalid or the report contains a lone CR or LF.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The schema version is not positive.</exception>
    public ConcernContentRevision(RevisionReference reference, int schemaVersion, ConcernContent content, byte[] reportBytes, string? blockMetadata = null)
    {
        ArgumentNullException.ThrowIfNull(reference);
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(reportBytes);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(schemaVersion);
        this.reportBytes = (byte[])reportBytes.Clone();
        try { _ = s_strictUtf8.GetString(this.reportBytes); }
        catch (DecoderFallbackException error) { throw new ArgumentException("Report bytes must be valid UTF-8.", nameof(reportBytes), error); }
        for (var index = 0; index < this.reportBytes.Length; index++)
        {
            var value = this.reportBytes[index];
            if (value == 13 && (index + 1 == this.reportBytes.Length || this.reportBytes[index + 1] != 10) ||
                value == 10 && (index == 0 || this.reportBytes[index - 1] != 13))
            {
                throw new ArgumentException("Report bytes must use CRLF line endings.", nameof(reportBytes));
            }
        }
        Reference = reference;
        SchemaVersion = schemaVersion;
        Content = content;
        BlockMetadata = blockMetadata;
        _canonicalEnvelope = CanonicalEnvelope.Write(schemaVersion, reference.Scope.RepositoryKey, content, blockMetadata);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Span<byte> length = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(length, _canonicalEnvelope.Length);
        hash.AppendData(length);
        hash.AppendData(_canonicalEnvelope);
        BinaryPrimitives.WriteInt32BigEndian(length, this.reportBytes.Length);
        hash.AppendData(length);
        hash.AppendData(this.reportBytes);
        Digest = Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    /// <summary>
    /// Returns a defensive copy so callers cannot rewrite retained evidence.
    /// </summary>
    /// <returns>A new array of the exact supplied bytes; O(n) time and allocation.</returns>
    public byte[] GetReportBytes() => (byte[])reportBytes.Clone();

    /// <summary>
    /// Compares scoped authored content for possible reuse without trusting a digest alone.
    /// </summary>
    /// <param name="other">Candidate immutable artifact; null never matches.</param>
    /// <returns>True only for equal digest, envelope bytes and report bytes. Revision identities may differ.</returns>
    /// <remarks>Worst-case O(n). This method grants no repository or tenant access.</remarks>
    public bool HasSameContent(ConcernContentRevision? other) => other is not null &&
        Digest == other.Digest && _canonicalEnvelope.AsSpan().SequenceEqual(other._canonicalEnvelope) &&
        reportBytes.AsSpan().SequenceEqual(other.reportBytes);
}
