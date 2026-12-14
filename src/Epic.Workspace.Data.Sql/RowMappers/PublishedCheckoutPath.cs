using Epic.Workspace.Data.Sql.Stores;
using Epic.Workspace.Domain;

namespace Epic.Workspace.Data.Sql.RowMappers;

/// <summary>
/// Decides which checkout path may leave the adapter: the stored one, or the one derived from the workspace folder.
/// </summary>
/// <remarks>
/// Consumers run Git in a published path. The database file is not trusted to choose a remote location,
/// so every stored value is judged again on every read, without touching the filesystem, even though
/// registration or the folder setting admitted it. The functions are pure and safe from any thread.
/// </remarks>
internal static class PublishedCheckoutPath
{
    /// <summary>
    /// Publishes the stored path of a checkout, or the managed path below the workspace folder when none is stored.
    /// </summary>
    /// <param name="stored">The checkout path exactly as the database holds it, or null for a checkout Epic manages.</param>
    /// <param name="workspaceFolder">The workspace folder exactly as the database holds it, or null when none is chosen.</param>
    /// <param name="checkoutName">The checkout name exactly as the database holds it.</param>
    /// <returns>
    /// The stored path when it does not name a UNC, WebDAV or device location. Without a stored path,
    /// <c>repos/&lt;checkout name&gt;</c> below the workspace folder. Null when the value that decides
    /// fails its rule.
    /// </returns>
    /// <remarks>
    /// A stored path means the checkout lives outside the workspace folder, and it wins: a stored path
    /// that fails publishes nothing and never falls back to the folder. A managed path needs a folder
    /// that still passes the folder rule and a checkout name that is one directory name, so neither
    /// value can lead out of the folder.
    /// </remarks>
    internal static string? From(string? stored, string? workspaceFolder, string checkoutName)
    {
        if (stored is not null)
        {
            return CheckoutLocation.IsLocal(stored) ? stored : null;
        }

        return WorkspaceLayout.TryCreate(workspaceFolder) is { } layout && WorkspaceLayout.IsManagedCheckoutName(checkoutName)
            ? layout.MainCheckoutPath(checkoutName)
            : null;
    }

    /// <summary>
    /// Publishes the path of a checkout that a store looked up.
    /// </summary>
    /// <param name="checkout">The stored values, or null when there is no such checkout.</param>
    /// <returns>The published path, or null when there is no checkout or no value that passes its rule.</returns>
    internal static string? From(StoredCheckout? checkout) =>
        checkout is null ? null : From(checkout.Path, checkout.WorkspaceFolder, checkout.CheckoutName);
}
