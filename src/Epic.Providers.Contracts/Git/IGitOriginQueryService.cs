namespace Epic.Providers.Contracts.Git;

/// <summary>
/// Gives the review use case the origin of a registered checkout.
/// </summary>
public interface IGitOriginQueryService
{
    /// <summary>
    /// Resolves origin from the checkout root without searching parent repositories.
    /// </summary>
    Task<string> GetOriginAsync(string? checkoutPath, CancellationToken cancellationToken);
}
