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

    /// <summary>
    /// Admits the content of one upload, given either as base64 bytes or as text.
    /// </summary>
    /// <param name="contentBase64">The file bytes, base64-encoded; null when the content is given as text.</param>
    /// <param name="contentText">The file content as text, stored as UTF-8 without a byte order mark; null when given as base64.</param>
    /// <returns>The bytes to store, at most <see cref="MarkdownDocument.MaximumSize"/> and valid UTF-8.</returns>
    /// <exception cref="ArgumentException">Both or neither form is given, the content is too large, or it is not valid UTF-8 or Unicode.</exception>
    /// <exception cref="FormatException">The base64 content is not valid base64.</exception>
    internal static byte[] DecodeUpload(string? contentBase64, string? contentText)
    {
        if ((contentBase64 is null) == (contentText is null))
        {
            throw new ArgumentException("Supply the file content once: as contentText or as contentBase64, not both and not neither.");
        }

        return contentText is null ? DecodeUpload(contentBase64!) : EncodeUpload(contentText);
    }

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
        return markdown.StartsWith('﻿') ? markdown[1..] : markdown;
    }

    // Every character takes at least one byte, so a longer text cannot fit and is refused before it is encoded.
    private static byte[] EncodeUpload(string contentText)
    {
        if (contentText.Length > MarkdownDocument.MaximumSize)
        {
            throw new ArgumentException(SizeError);
        }

        byte[] bytes;
        try { bytes = s_utf8.GetBytes(contentText); }
        catch (EncoderFallbackException) { throw new ArgumentException("The Markdown text must be valid Unicode."); }
        return bytes.Length > MarkdownDocument.MaximumSize ? throw new ArgumentException(SizeError) : bytes;
    }
}
