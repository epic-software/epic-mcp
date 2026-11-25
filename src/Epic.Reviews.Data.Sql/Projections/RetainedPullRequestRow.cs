namespace Epic.Reviews.Data.Sql.Projections;

/// <summary>
/// Holds the identity of one pull request that is retained for review.
/// </summary>
/// <remarks>A query result, not a table. It is never tracked or saved.</remarks>
internal sealed class RetainedPullRequestRow
{
    /// <summary>
    /// The stored identity of the catalog repository the pull request is retained for.
    /// </summary>
    public required string RepositoryId { get; init; }

    /// <summary>
    /// The provider that hosts the target repository.
    /// </summary>
    public required string Provider { get; init; }

    /// <summary>
    /// The organization of the target repository at the provider.
    /// </summary>
    public required string ProviderOrganization { get; init; }

    /// <summary>
    /// The identity the provider gives the target repository.
    /// </summary>
    public required string NativeRepositoryId { get; init; }

    /// <summary>
    /// The reference of the pull request within the target repository.
    /// </summary>
    public required string ProviderPrKey { get; init; }
}
