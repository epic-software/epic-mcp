using System.Text;
using Epic.Index.Domain;

namespace Epic.Index;

/// <summary>
/// Shares byte admission and decoding between document and dossier use cases.
/// </summary>
internal static class MarkdownContent
{
    private static readonly UTF8Encoding s_utf8 = new(false, true);
    private const string SizeError = "Markdown uploads are limited to 10 MiB.";

    internal static byte[] DecodeUpload(string contentBase64)
    {
        ArgumentNullException.ThrowIfNull(contentBase64);
        if (contentBase64.Length > (MarkdownDocument.MaximumSize + 2) / 3 * 4)
        {
            throw new ArgumentException(SizeError);
        }

        var bytes = Convert.FromBase64String(contentBase64);
        if (bytes.Length > MarkdownDocument.MaximumSize)
        {
            throw new ArgumentException(SizeError);
        }

        try { s_utf8.GetCharCount(bytes); }
        catch (DecoderFallbackException) { throw new ArgumentException("The Markdown file must contain valid UTF-8."); }
        return bytes;
    }

    internal static string Decode(byte[] bytes)
    {
        var markdown = s_utf8.GetString(bytes);
        return markdown.StartsWith('\uFEFF') ? markdown[1..] : markdown;
    }
}
