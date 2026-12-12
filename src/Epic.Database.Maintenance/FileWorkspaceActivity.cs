using Epic.Workspace.Contracts;

namespace Epic.Database.Maintenance;

/// <summary>
/// Keeps activity locks beside the installation catalog and releases them when their host exits.
/// </summary>
internal sealed class FileWorkspaceActivity(string databasePath) : IWorkspaceActivity
{
    private readonly string _directory = DirectoryPath(databasePath);

    /// <summary>
    /// Locates the locks beside the installation database.
    /// </summary>
    internal static string DirectoryPath(string databasePath) => databasePath + ".workspace-activity";

    /// <inheritdoc />
    public IDisposable Acquire(Guid workspaceId, bool exclusive = false)
    {
        Directory.CreateDirectory(_directory);
        string path = Path.Join(_directory, workspaceId.ToString("N"));
        FileStream lease;
        try
        {
            lease = File.Open(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, exclusive ? FileShare.None : FileShare.ReadWrite);
        }
        catch (IOException error) when (IsContention(error))
        {
            throw new WorkspaceActivityBusyException(error);
        }

        if (exclusive)
        {
            try
            {
                VerifyExclusive(path);
            }
            catch
            {
                lease.Dispose();
                throw;
            }
        }

        return lease;
    }

    private static void VerifyExclusive(string path)
    {
        try
        {
            // Unix FileStream can open successfully without locking when the filesystem does not support flock.
            using FileStream probe = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException error) when (IsContention(error))
        {
            return;
        }

        throw new IOException("The workspace activity directory does not enforce exclusive file locks.");
    }

    private static bool IsContention(IOException error) => OperatingSystem.IsWindows()
        ? error.HResult is unchecked((int)0x80070020) or unchecked((int)0x80070021)
        : error.HResult is 11 or 35;
}
