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
    /// <exception cref="IndexRuleException">Both or neither form is given, the content is too large, or it is not valid UTF-8 or Unicode.</exception>
    internal static byte[] DecodeUpload(string? contentBase64, string? contentText)
    {
        if ((contentBase64 is null) == (contentText is null))
        {
            throw new IndexRuleException("Supply the file content once: as contentText or as contentBase64, not both and not neither.");
        }

        return contentText is null ? DecodeUpload(contentBase64!) : EncodeUpload(contentText);
    }

    /// <summary>
    /// Admits base64 Markdown as valid UTF-8 within the upload size limit.
    /// </summary>
    internal static byte[] DecodeUpload(string contentBase64)
    {
        ArgumentNullException.ThrowIfNull(contentBase64);
        if (contentBase64.Length > (MarkdownDocument.MaximumSize + 2) / 3 * 4)
        {
            throw new IndexRuleException(SizeError, nameof(contentBase64));
        }

        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(contentBase64);
        }
        catch (FormatException error)
        {
            throw new IndexRuleException("The Markdown content must be valid base64.", nameof(contentBase64), error);
        }
        if (bytes.Length > MarkdownDocument.MaximumSize)
        {
            throw new IndexRuleException(SizeError, nameof(contentBase64));
        }

        try { s_utf8.GetCharCount(bytes); }
        catch (DecoderFallbackException) { throw new IndexRuleException("The Markdown file must contain valid UTF-8.", nameof(contentBase64)); }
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
            throw new IndexRuleException(SizeError, nameof(contentText));
        }

        byte[] bytes;
        try { bytes = s_utf8.GetBytes(contentText); }
        catch (EncoderFallbackException) { throw new IndexRuleException("The Markdown text must be valid Unicode.", nameof(contentText)); }
        return bytes.Length > MarkdownDocument.MaximumSize ? throw new IndexRuleException(SizeError, nameof(contentText)) : bytes;
    }
}
