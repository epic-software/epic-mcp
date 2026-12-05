namespace Epic.Workspace.Domain;

/// <summary>
/// Decides whether a checkout path may be handed to tools that run on the Epic host.
/// </summary>
/// <remarks>
/// The decision reads only the path text and never touches the filesystem, so judging a UNC, WebDAV
/// or device path cannot start an outbound session. A stored path is judged again when it is read,
/// because the database file may come from somewhere other than this installation.
/// </remarks>
public static class CheckoutLocation
{
    /// <summary>
    /// Rejects every path that names a remote or device location.
    /// </summary>
    /// <param name="path">A stored or caller-supplied checkout path. Null and empty are not local.</param>
    /// <returns>
    /// False for UNC, WebDAV, device and syntactically invalid paths. True for a path rooted at a
    /// drive letter on Windows or at "/" elsewhere, and for a relative path, which resolves under
    /// the host's own working directory.
    /// </returns>
    /// <remarks>
    /// This is the safety rule, not the registration rule: registration additionally requires an
    /// absolute, existing folder. A drive letter mapped to a network share is accepted, because the
    /// user created that mapping.
    /// </remarks>
    public static bool IsLocal(string? path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return false;
        }

        if (HasRemotePrefix(path))
        {
            return false;
        }

        if (!Path.IsPathFullyQualified(path))
        {
            return true;
        }

        string? root;
        try
        {
            root = Path.GetPathRoot(Path.GetFullPath(path));
        }
        catch (Exception error) when (error is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }

        return HasLocalRoot(root);
    }

    /// <summary>
    /// Detects UNC and device prefixes before path normalization can change their spelling.
    /// </summary>
    public static bool HasRemotePrefix(string path) => path.StartsWith(@"\\", StringComparison.Ordinal) || path.StartsWith("//", StringComparison.Ordinal);

    /// <summary>
    /// Accepts a drive-letter root on Windows or the filesystem root on POSIX for a normalized checkout path.
    /// </summary>
    public static bool HasLocalRoot(string? root) => OperatingSystem.IsWindows()
            ? root is { Length: 3 } && char.IsAsciiLetter(root[0]) && root[1] == ':' && (root[2] == '\\' || root[2] == '/')
            : root == "/";
}
