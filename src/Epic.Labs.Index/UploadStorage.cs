using System.Security.Cryptography;
using System.Text;
using Epic.Labs.Index.Domain;

namespace Epic.Labs.Index;

/// <summary>
/// Keeps the physical upload namespace workspace-owned and serializes file promotion with recovery.
/// </summary>
internal sealed class UploadStorage(string root)
{
    private const int MaximumPathLength = 240;

    /// <summary>
    /// Reserves the workspace code for one workspace across Epic processes using this root.
    /// </summary>
    internal FileStream Acquire(Guid workspaceId, string code, CancellationToken cancellationToken)
    {
        UploadName.Validate(code, nameof(code));
        EnsureDirectory(root);
        var workspaceDirectory = Path.Combine(root, code);
        var ownerPath = CheckedPath(workspaceDirectory, ".index-owner");
        EnsureDirectory(workspaceDirectory);
        RejectLink(ownerPath);

        FileStream lease;
        for (var attempt = 0; ; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                lease = new FileStream(ownerPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                break;
            }
            catch (IOException error) when (attempt < 100 && (error.HResult & 0xffff) is 32 or 33)
            {
                cancellationToken.WaitHandle.WaitOne(50);
            }
        }

        try
        {
            if (lease.Length == 0)
            {
                lease.Write(Encoding.ASCII.GetBytes(workspaceId.ToString("D")));
                lease.Flush(flushToDisk: true);
            }
            else
            {
                using var reader = new StreamReader(lease, Encoding.ASCII, leaveOpen: true);
                if (lease.Length != 36 || !Guid.TryParseExact(reader.ReadToEnd(), "D", out var owner) || owner != workspaceId)
                    throw new InvalidOperationException("This workspace code is already reserved by another Index storage owner.");
            }

            return lease;
        }
        catch
        {
            lease.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Checks the complete destination before the folder can be offered for upload.
    /// </summary>
    internal void ValidateFolder(string code, string shortKey, string folderName) =>
        Paths(code, shortKey, folderName, new DocumentId("00000000"), create: false);

    /// <summary>
    /// Resolves both file names within the same directory so promotion stays on one volume.
    /// </summary>
    internal (string Staged, string Final) Paths(string code, string shortKey, string folderName, DocumentId id, bool create)
    {
        UploadName.Validate(code, nameof(code));
        UploadName.Validate(shortKey, nameof(shortKey));
        UploadName.Validate(folderName, nameof(folderName));
        var workspaceDirectory = Path.Combine(root, code);
        var indexDirectory = Path.Combine(workspaceDirectory, "index");
        var knowledgeDirectory = Path.Combine(indexDirectory, shortKey);
        var uploadsDirectory = Path.Combine(knowledgeDirectory, "uploads");
        var folder = Path.Combine(uploadsDirectory, folderName);
        var final = CheckedPath(folder, id.StoredFileName);
        var staged = CheckedPath(folder, id.Value + ".tmp");

        foreach (var directory in new[] { root, workspaceDirectory, indexDirectory, knowledgeDirectory, uploadsDirectory, folder })
        {
            if (create) EnsureDirectory(directory);
            else RejectLink(directory);
        }

        RejectLink(staged);
        RejectLink(final);
        return (staged, final);
    }

    /// <summary>
    /// Identifies a fully staged file after an interruption.
    /// </summary>
    internal static bool Matches(string path, long size, string digest)
    {
        if (!File.Exists(path)) return false;
        using var stream = File.OpenRead(path);
        return stream.Length == size && Convert.ToHexString(SHA256.HashData(stream)) == digest;
    }

    private static string CheckedPath(string parent, string name)
    {
        var path = Path.Combine(parent, name);
        if (path.Length > MaximumPathLength)
            throw new ArgumentException($"The upload path exceeds {MaximumPathLength} characters. Use a shorter folder or index name.");

        return path;
    }

    private static void EnsureDirectory(string path)
    {
        RejectLink(path);
        Directory.CreateDirectory(path);
        RejectLink(path);
    }

    private static void RejectLink(string path)
    {
        try
        {
            if (File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("Upload paths cannot traverse a junction or symbolic link.");
        }
        catch (FileNotFoundException) { }
        catch (DirectoryNotFoundException) { }
    }
}
