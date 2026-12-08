namespace Epic.Workspace.Data.Sql.Stores;

/// <summary>
/// Holds the stored values a checkout path is published from, exactly as the database holds them.
/// </summary>
/// <param name="Path">The path of a checkout outside the workspace folder, or null for a checkout Epic manages.</param>
/// <param name="WorkspaceFolder">The folder of the checkout's workspace, or null when none is chosen.</param>
/// <param name="CheckoutName">The checkout name.</param>
/// <remarks>Nothing here is judged. Publish a path through <see cref="RowMappers.PublishedCheckoutPath"/>.</remarks>
internal sealed record StoredCheckout(string? Path, string? WorkspaceFolder, string CheckoutName);
