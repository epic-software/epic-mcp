namespace Epic.Labs.Workspace;

/// <summary>
/// Gives the review use case the origin of a registered checkout.
/// </summary>
internal interface ICheckoutOriginReader
{
    /// <summary>
    /// Resolves origin from the checkout root without searching parent repositories.
    /// </summary>
    Task<string> ReadAsync(string? checkoutPath, CancellationToken cancellationToken);
}
