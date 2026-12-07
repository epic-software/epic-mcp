namespace Epic.Reviews.Contracts.Evidence;

/// <summary>
/// Retains an observation supplied as revision evidence.
/// </summary>
/// <param name="Id">Your own id for this observation, unique within the evidence.</param>
/// <param name="RevisionRepositoryKey">Repository key of the evidence revision the observation verifies.</param>
/// <param name="RevisionId">ID of the evidence revision the observation verifies.</param>
/// <param name="SourceRepositoryKey">Repository key of the source the observation was made against.</param>
/// <param name="SourceCommit">Full Git commit SHA the observation was made against.</param>
/// <param name="Outcome">What the verification concluded, in your words.</param>
/// <param name="Location">The file and lines the observation concerns; null when it concerns no single place.</param>
/// <param name="RecordedAt">When the observation was recorded, as an ISO 8601 time; null when unknown.</param>
/// <param name="ReproductionDate">When the concern was reproduced for this observation, as an ISO 8601 time; null when it was not or the time is unknown.</param>
/// <param name="SuppliedAuthority">Who vouches for the observation, such as a person or a tool; null when unknown.</param>
/// <param name="Preconditions">Conditions that held when the observation was made; null when none were recorded.</param>
/// <param name="Scope">What the observation covers and what it leaves out; null when not stated.</param>
public sealed record ObservationPayload(
    string Id,
    string RevisionRepositoryKey,
    string RevisionId,
    string SourceRepositoryKey,
    string SourceCommit,
    string Outcome,
    CodeLocationPayload? Location = null,
    DateTimeOffset? RecordedAt = null,
    DateTimeOffset? ReproductionDate = null,
    string? SuppliedAuthority = null,
    string? Preconditions = null,
    string? Scope = null);
