using System.IO.Compression;
using System.Text;
using Epic.Designer.Contracts;

namespace Epic.Designer;

/// <summary>
/// Reads source text from one tracked file and reuses its ZIP directory for all selected entries.
/// </summary>
/// <param name="bytes">The exact bytes returned for the tracked file.</param>
internal sealed class GitEvidenceText(byte[] bytes) : IDisposable
{
    private static readonly UTF8Encoding s_utf8 = new(false, true);
    private ZipArchive? _archive;
    private Dictionary<string, ZipArchiveEntry?>? _entries;

    /// <summary>
    /// Decodes a standalone file or one exact, bounded ZIP member.
    /// </summary>
    internal async Task<string> ReadAsync(string? archiveEntryPath, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        byte[] content = archiveEntryPath is null ? bytes : await ReadEntryAsync(archiveEntryPath, cancellationToken).ConfigureAwait(false);

        try
        {
            string text = s_utf8.GetString(content);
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

    /// <inheritdoc />
    public void Dispose() => _archive?.Dispose();

    private async Task<byte[]> ReadEntryAsync(string path, CancellationToken cancellationToken)
    {
        try
        {
            ZipArchiveEntry? selected = Entries(cancellationToken).GetValueOrDefault(path);
            if (selected is null || !IsRegularFile(selected))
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

    private static bool IsRegularFile(ZipArchiveEntry entry)
    {
        const int DosDirectory = 0x10;
        const int UnixTypeMask = 0xF000;
        const int UnixRegularFile = 0x8000;
        int unixType = (entry.ExternalAttributes >> 16) & UnixTypeMask;
        return entry.FullName.Length != 0 && entry.FullName[^1] is not ('/' or '\\')
            && (entry.ExternalAttributes & DosDirectory) == 0 && unixType is 0 or UnixRegularFile;
    }

    private Dictionary<string, ZipArchiveEntry?> Entries(CancellationToken cancellationToken)
    {
        if (_entries is not null)
        {
            return _entries;
        }

        _archive = new(new MemoryStream(bytes, writable: false), ZipArchiveMode.Read);
        var entries = new Dictionary<string, ZipArchiveEntry?>(StringComparer.Ordinal);
        foreach (ZipArchiveEntry entry in _archive.Entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string path = entry.FullName.Replace('\\', '/');
            if (!entries.TryAdd(path, entry))
            {
                entries[path] = null;
            }
        }

        return _entries = entries;
    }
}
