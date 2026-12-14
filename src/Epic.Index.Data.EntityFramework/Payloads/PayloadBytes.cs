using System.Runtime.InteropServices;

namespace Epic.Index.Data.EntityFramework.Payloads;

/// <summary>
/// Gives the bytes of a document as the array a row keeps.
/// </summary>
internal static class PayloadBytes
{
    /// <summary>
    /// Returns the array behind the bytes when they are the whole of one, and a copy otherwise.
    /// </summary>
    /// <param name="bytes">The original bytes of a document.</param>
    /// <returns>An array with exactly these bytes. The caller must not change it during the operation.</returns>
    internal static byte[] Of(ReadOnlyMemory<byte> bytes) =>
        MemoryMarshal.TryGetArray(bytes, out ArraySegment<byte> segment) && segment.Offset == 0 && segment.Count == segment.Array!.Length
            ? segment.Array
            : bytes.ToArray();
}
