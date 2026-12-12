using System.ComponentModel;
using System.Diagnostics;

namespace Epic.Mcp.Host.Hosted;

/// <summary>
/// Opens a page in the browser that the person uses.
/// </summary>
internal static class SystemBrowser
{
    /// <summary>
    /// Asks the operating system to open a page. When that fails nothing is reported: the caller printed the address,
    /// and the person opens it.
    /// </summary>
    /// <param name="page">An HTTPS address. Anything else is not opened, because the operating system would start
    /// whichever program is registered for it.</param>
    internal static void Open(Uri page)
    {
        if (!page.IsAbsoluteUri || page.Scheme != Uri.UriSchemeHttps)
        {
            return;
        }

        try
        {
            using var browser = Process.Start(new ProcessStartInfo(page.AbsoluteUri) { UseShellExecute = true });
        }
        catch (Exception failure) when (failure is Win32Exception or InvalidOperationException or PlatformNotSupportedException or IOException)
        {
            // No browser could be started from here, as on a machine without a desktop.
        }
    }
}
