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
            var cause = new Win32Exception(Marshal.GetLastPInvokeError());
            throw new IOException($"Could not publish the database snapshot to '{destination}'. The destination must support hard links. {cause.Message}", cause);
        }
    }

    /// <summary>
    /// Reports a leftover temporary snapshot without hiding the outcome of the backup.
    /// </summary>
    internal static void CleanUp(string snapshot, TextWriter diagnostics)
    {
        try
        {
            File.Delete(snapshot);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            diagnostics.WriteLine($"Could not remove temporary backup '{snapshot}'. {error.Message}");
        }
    }

    [LibraryImport("libc", EntryPoint = "link", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int Link(string snapshot, string destination);
}
