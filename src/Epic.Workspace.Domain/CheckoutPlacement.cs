namespace Epic.Workspace.Domain;

/// <summary>
/// States where the checkout of a workspace repository lives: in the workspace folder, or at a path of its own.
/// </summary>
/// <remarks>
/// A managed checkout has no path of its own. Its path is composed from the workspace folder and the
/// checkout name, so it follows the folder when the user moves it. An external checkout keeps the path
/// it was registered with and never falls back to the folder. Instances are immutable. Two external
/// placements are equal when their path texts are equal, compared ordinally.
/// </remarks>
public sealed record CheckoutPlacement
{
    private CheckoutPlacement(string? externalPath) => ExternalPath = externalPath;

    /// <summary>
    /// The placement of a checkout that lives in the workspace folder.
    /// </summary>
    public static CheckoutPlacement Managed { get; } = new(externalPath: null);

    /// <summary>
    /// The path of an external checkout exactly as it was given, or null for a managed checkout.
    /// </summary>
    public string? ExternalPath { get; }

    /// <summary>
    /// True when the checkout lives in the workspace folder and has no path of its own.
    /// </summary>
    public bool IsManaged => ExternalPath is null;

    /// <summary>
    /// Places a checkout at a path of its own, outside the workspace folder.
    /// </summary>
    /// <param name="path">A nonblank path that does not name a UNC, WebDAV or device location.</param>
    /// <returns>The external placement, with the path retained as given.</returns>
    /// <exception cref="WorkspaceRuleException">The path is null or blank, or fails <see cref="CheckoutLocation.IsLocal"/>.</exception>
    /// <remarks>
    /// This is the safety rule only and reads the path text alone. Whether the folder is absolute and
    /// exists is judged by the registration use case, which may touch the filesystem.
    /// </remarks>
    public static CheckoutPlacement External(string path)
    {
        WorkspaceGuard.Text(path, "A checkout folder is required.", nameof(path));
        return CheckoutLocation.IsLocal(path)
            ? new(path)
            : throw new WorkspaceRuleException("Use a checkout folder on this host. Network and device paths are not supported.", nameof(path));
    }

    /// <summary>
    /// Rebuilds the placement of a retained checkout from its stored path.
    /// </summary>
    /// <param name="storedPath">The path exactly as storage holds it, or null for a managed checkout.</param>
    /// <returns>The managed placement for null. Otherwise an external placement that keeps the stored text.</returns>
    /// <remarks>
    /// A retained path is not judged here. A checkout whose stored path no longer passes
    /// <see cref="CheckoutLocation.IsLocal"/> therefore stays external and never falls back to the workspace
    /// folder. <see cref="Workspace.CheckoutPath"/> judges the path again before it hands it out.
    /// </remarks>
    public static CheckoutPlacement Restore(string? storedPath) => storedPath is null ? Managed : new(storedPath);
}
