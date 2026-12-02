using Epic.Workspace.Domain;

namespace Epic.Workspace.Data.Sql.RowMappers;

/// <summary>
/// Decides whether a stored checkout path may leave the adapter.
/// </summary>
/// <remarks>
/// Consumers run Git in a published path. The database file is not trusted to choose a remote location,
/// so a stored path is judged again on every read, without touching the filesystem, even though
/// registration admitted it. The function is pure and safe from any thread.
/// </remarks>
internal static class PublishedCheckoutPath
{
    /// <summary>
    /// Publishes a stored checkout path only when it does not name a remote or device location.
    /// </summary>
    /// <param name="stored">The path exactly as the database holds it.</param>
    /// <returns>The path, or null when it is absent or is a UNC, WebDAV or device path.</returns>
    internal static string? From(string? stored) => CheckoutLocation.IsLocal(stored) ? stored : null;
}
