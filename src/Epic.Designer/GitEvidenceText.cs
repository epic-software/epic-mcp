using System.IO.Compression;
using System.Text;
using Epic.Designer.Contracts;

namespace Epic.Designer;

/// <summary>
/// Reads source text from Git bytes without writing archive entries to disk.
/// </summary>
internal static class GitEvidenceText
{
    private static readonly UTF8Encoding s_utf8 = new(false, true);

    /// <summary>
    /// Decodes a standalone file or one exact, bounded ZIP member.
    /// </summary>
    internal static async Task<string> ReadAsync(byte[] bytes, string? archiveEntryPath, CancellationToken cancellationToken)
    {
        if (archiveEntryPath is not null)
        {
            bytes = await ReadEntryAsync(bytes, archiveEntryPath, cancellationToken).ConfigureAwait(false);
        }

        try
        {
            string text = s_utf8.GetString(bytes);
            if (text.Contains('\0', StringComparison.Ordinal))
            {
                throw new DesignerValidationException("The selected file must be UTF-8 text.");
            }

            return text;
        }
        catch (DecoderFallbackException)
        {
            throw new DesignerValidationException("The selected file must be UTF-8 text.");
        }
    }

    private static async Task<byte[]> ReadEntryAsync(byte[] bytes, string path, CancellationToken cancellationToken)
    {
        try
        {
            using var buffer = new MemoryStream(bytes, writable: false);
            using var archive = new ZipArchive(buffer, ZipArchiveMode.Read);
            ZipArchiveEntry[] matches = archive.Entries.Where(entry => entry.FullName.Replace('\\', '/') == path).Take(2).ToArray();
            if (matches is not [ZipArchiveEntry selected] || selected.Name.Length == 0
                || ((selected.ExternalAttributes >> 16) & 0xF000) == 0xA000)
            {
                throw new DesignerValidationException("The archive must contain one regular entry with the selected path.");
            }

            if (selected.Length < 0 || selected.Length > HostedGitSource.FileLimit)
            {
                throw new DesignerValidationException("The selected archive entry exceeds the inspection size limit.");
            }

            var entryBytes = new byte[(int)selected.Length];
            await using Stream stream = selected.Open();
            await stream.ReadExactlyAsync(entryBytes, cancellationToken).ConfigureAwait(false);
            if (stream.ReadByte() != -1)
            {
                throw new DesignerValidationException("The selected archive entry has inconsistent length.");
            }

            return entryBytes;
        }
        catch (Exception error) when (error is InvalidDataException or EndOfStreamException)
        {
            throw new DesignerValidationException("The selected file must be a readable ZIP archive with the requested text entry.");
        }
    }
}
