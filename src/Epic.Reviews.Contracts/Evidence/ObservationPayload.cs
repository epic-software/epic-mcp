namespace Epic.Reviews.Contracts.Evidence;

/// <summary>
/// Retains an observation supplied as revision evidence.
/// </summary>
public sealed record ObservationPayload(string Id, string RevisionRepositoryKey, string RevisionId,
    string SourceRepositoryKey, string SourceCommit, string Outcome, CodeLocationPayload? Location = null,
    DateTimeOffset? RecordedAt = null, DateTimeOffset? ReproductionDate = null,
    string? SuppliedAuthority = null, string? Preconditions = null, string? Scope = null);
