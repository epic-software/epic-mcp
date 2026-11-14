using System.Text.Json.Serialization;
using Epic.Reviews.Domain.PullRequests;

namespace Epic.Reviews;

/// <summary>
/// Preserves the MCP pull request fields independently of the persisted aggregate.
/// </summary>
public sealed record PullRequestPayload(PullRequestRepositoryPayload TargetRepository, long? Number, string? ExternalReference,
    PullRequestRepositoryPayload? SourceRepository, string? SourceRefName, string? TargetRefName,
    string? Title, string? Status, bool? IsDraft, string? CreatedBy, DateTimeOffset? CreatedAtUtc,
    DateTimeOffset? ClosedAtUtc, Uri? WebUrl, DateTimeOffset ObservedAtUtc)
{
    /// <summary>
    /// Returns the canonical reference assigned by the domain on reads.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Reference { get; init; }

    /// <summary>
    /// Validates an incoming observation through the domain invariants.
    /// </summary>
    internal PullRequest ToDomain() => new(
        TargetRepository?.ToDomain() ?? throw new ArgumentException("A pull request requires a target repository."),
        Number, ExternalReference, SourceRepository?.ToDomain(), SourceRefName, TargetRefName, Title, Status,
        IsDraft, CreatedBy, CreatedAtUtc, ClosedAtUtc, WebUrl, ObservedAtUtc);

    /// <summary>
    /// Projects the public observation without exposing aggregate members.
    /// </summary>
    public static PullRequestPayload FromDomain(PullRequest value) => new(
        PullRequestRepositoryPayload.FromDomain(value.TargetRepository), value.Number, value.ExternalReference,
        value.SourceRepository is { } source ? PullRequestRepositoryPayload.FromDomain(source) : null,
        value.SourceRefName, value.TargetRefName, value.Title, value.Status, value.IsDraft, value.CreatedBy,
        value.CreatedAtUtc, value.ClosedAtUtc, value.WebUrl, value.ObservedAtUtc)
    { Reference = value.Reference };
}

/// <summary>
/// Keeps the provider repository identity stable on the wire.
/// </summary>
public sealed record PullRequestRepositoryPayload(string Provider, string Organization, string NativeRepositoryId)
{
    /// <summary>
    /// Validates the identity before admitting an observation.
    /// </summary>
    internal PullRequestRepository ToDomain() => new(Provider, Organization, NativeRepositoryId);

    /// <summary>
    /// Copies only the repository identity exposed to the caller.
    /// </summary>
    internal static PullRequestRepositoryPayload FromDomain(PullRequestRepository value) =>
        new(value.Provider, value.Organization, value.NativeRepositoryId);
}
