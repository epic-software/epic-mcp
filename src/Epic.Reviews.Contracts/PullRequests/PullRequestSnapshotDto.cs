using System.ComponentModel;
using System.Globalization;
using Epic.Reviews.Contracts.Repositories;
using Epic.Workspace.Contracts;

namespace Epic.Reviews.Contracts.PullRequests;

/// <summary>
/// Keeps external and numeric references scoped to their provider repository.
/// </summary>
/// <param name="Repository">The provider repository the pull request belongs to.</param>
/// <param name="Reference">Epic's reference of the pull request in that repository: number: followed by its number, or external: followed by the provider's own reference.</param>
public sealed record PullRequestLocatorDto(
    ProviderRepositoryDto Repository,
    string Reference)
{
    private const string NumberPrefix = "number:";
    private const string ExternalPrefix = "external:";

    /// <summary>
    /// Writes the reference of a pull request that its provider numbers.
    /// </summary>
    /// <param name="number">The provider's number of the pull request.</param>
    /// <returns>The reference text, which <see cref="TryGetNumber"/> reads back.</returns>
    public static string FormatNumber(long number) => NumberPrefix + number.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// Writes the reference of a pull request that its provider identifies by a text of its own.
    /// </summary>
    /// <param name="externalReference">The provider's text. May be <see langword="null"/>.</param>
    /// <returns>The reference text. It never reads back as a number.</returns>
    public static string FormatExternal(string? externalReference) => ExternalPrefix + externalReference;

    /// <summary>
    /// Reads the provider's number from the reference.
    /// </summary>
    /// <param name="number">The number, or zero when the reference does not carry a usable one.</param>
    /// <returns>
    /// <see langword="true"/> when the reference was written by <see cref="FormatNumber"/> and its number is
    /// positive and fits in 32 bits; otherwise <see langword="false"/>. Leading zeros are accepted.
    /// </returns>
    public bool TryGetNumber(out int number)
    {
        number = 0;
        return Reference is { } reference
            && reference.StartsWith(NumberPrefix, StringComparison.Ordinal)
            && int.TryParse(reference.AsSpan(NumberPrefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out number)
            && number > 0;
    }
}

/// <summary>
/// Transfers observed provider facts without granting authority over a local review.
/// </summary>
public sealed record PullRequestSnapshotDto(ProviderRepositoryDto TargetRepository, long? Number, string? ExternalReference,
    ProviderRepositoryDto? SourceRepository, string? SourceRefName, string? TargetRefName,
    string? Title, string? Status, bool? IsDraft, string? CreatedBy, DateTimeOffset? CreatedAtUtc,
    DateTimeOffset? ClosedAtUtc, Uri? WebUrl, DateTimeOffset ObservedAtUtc)
{
    /// <summary>
    /// Distinguishes provider numbering from opaque external references.
    /// </summary>
    public string Reference => Number is { } number
        ? PullRequestLocatorDto.FormatNumber(number)
        : PullRequestLocatorDto.FormatExternal(ExternalReference);

    /// <summary>
    /// Keeps identity intact across provider and module boundaries.
    /// </summary>
    public PullRequestLocatorDto Identity => new(TargetRepository, Reference);
}

/// <summary>
/// Keeps provider description text available without a second request.
/// </summary>
public sealed record PullRequestPreviewDto(PullRequestSnapshotDto Observation, string? Description,
    string? MergeStatus = null, PullRequestReviewerDto[]? Reviewers = null);
