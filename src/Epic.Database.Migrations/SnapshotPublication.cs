using System.ComponentModel;
using System.Runtime.InteropServices;

namespace Epic.Database.Migrations;

/// <summary>
/// Gives exactly one completed snapshot the requested destination name.
/// </summary>
internal static partial class SnapshotPublication
{
    /// <summary>
    /// Claims the name atomically in the snapshot's directory, even if another publisher arrives first.
    /// </summary>
    internal static void Publish(string snapshot, string destination)
    {
        if (OperatingSystem.IsWindows())
        {
            File.Move(snapshot, destination);
            return;
        }

        // POSIX rename can replace a destination created between the runtime's check and rename.
        // Linking the completed file claims the name in one operation. The caller removes the temporary name.
        if (Link(snapshot, destination) != 0)
        {
            throw new IOException("Could not publish the database snapshot.", new Win32Exception(Marshal.GetLastPInvokeError()));
        }
    }

    [LibraryImport("libc", EntryPoint = "link", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int Link(string snapshot, string destination);
}
