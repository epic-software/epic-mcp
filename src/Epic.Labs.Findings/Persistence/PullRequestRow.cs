using Epic.Domain.Reviews.PullRequest;

namespace Epic.Labs.Findings.Persistence;

/// <summary>Stores provider metadata separately from Finding evidence.</summary>
internal sealed class PullRequestRow
{
    public required string RepositoryKey { get; init; }
    public required string Reference { get; init; }
    public required string Provider { get; init; }
    public required string Organization { get; init; }
    public required string NativeRepositoryId { get; init; }
    public RepositoryIdentity? SourceRepository { get; set; }
    public long? Number { get; set; }
    public string? ExternalReference { get; set; }
    public string? SourceRefName { get; set; }
    public string? TargetRefName { get; set; }
    public string? Title { get; set; }
    public string? Status { get; set; }
    public bool? IsDraft { get; set; }
    public string? CreatedBy { get; set; }
    public DateTimeOffset? CreatedAtUtc { get; set; }
    public DateTimeOffset? ClosedAtUtc { get; set; }
    public string? WebUrl { get; set; }
    public DateTimeOffset ObservedAtUtc { get; set; }

    /// <summary>Reconstructs the validated observation for callers.</summary>
    internal PullRequest ToDomain() => new(new(Provider, Organization, NativeRepositoryId), Number, ExternalReference,
        SourceRepository, SourceRefName, TargetRefName, Title, Status, IsDraft, CreatedBy, CreatedAtUtc, ClosedAtUtc,
        WebUrl is null ? null : new Uri(WebUrl), ObservedAtUtc);

    /// <summary>Copies provider facts without changing the row identity.</summary>
    internal void Observe(PullRequest value)
    {
        SourceRepository = value.SourceRepository;
        Number = value.Number;
        ExternalReference = value.ExternalReference;
        SourceRefName = value.SourceRefName;
        TargetRefName = value.TargetRefName;
        Title = value.Title;
        Status = value.Status;
        IsDraft = value.IsDraft;
        CreatedBy = value.CreatedBy;
        CreatedAtUtc = value.CreatedAtUtc;
        ClosedAtUtc = value.ClosedAtUtc;
        WebUrl = value.WebUrl?.AbsoluteUri;
        ObservedAtUtc = value.ObservedAtUtc;
    }
}
