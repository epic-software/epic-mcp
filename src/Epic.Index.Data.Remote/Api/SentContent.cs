using System.Buffers.Text;
using System.Text;

namespace Epic.Index.Data.Remote.Api;

/// <summary>
/// Measures the content that a write sends, so that the size in its answer can be held against it.
/// </summary>
internal static class SentContent
{
    /// <summary>
    /// Counts the bytes of the file that the host makes of the content of a write.
    /// </summary>
    /// <param name="base64">The bytes of the file, base64-encoded, or <see langword="null"/>.</param>
    /// <param name="text">The text of the file, which the host stores in UTF-8 without a byte order mark, or <see langword="null"/>.</param>
    /// <returns>
    /// The number of bytes, or <see langword="null"/> for content that no host may store: given twice or not at all, or
    /// not in base64. An answer that says that such content was stored names no size that fits it.
    /// </returns>
    internal static long? Bytes(string? base64, string? text)
    {
        if (text is not null)
        {
            return base64 is null ? Encoding.UTF8.GetByteCount(text) : null;
        }

        return base64 is not null && Base64.IsValid(base64, out int bytes) ? bytes : null;
    }
}
