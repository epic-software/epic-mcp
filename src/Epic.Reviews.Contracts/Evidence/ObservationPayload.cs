using System.ComponentModel;

namespace Epic.Reviews.Contracts.Evidence;

/// <summary>
/// Retains an observation supplied as revision evidence.
/// </summary>
public sealed record ObservationPayload(
    [property: Description("Your own id for this observation, unique within the evidence.")] string Id,
    [property: Description("Repository key of the evidence revision the observation verifies.")] string RevisionRepositoryKey,
    [property: Description("ID of the evidence revision the observation verifies.")] string RevisionId,
    [property: Description("Repository key of the source the observation was made against.")] string SourceRepositoryKey,
    [property: Description("Full Git commit SHA the observation was made against.")] string SourceCommit,
    [property: Description("What the verification concluded, in your words.")] string Outcome,
    [property: Description("The file and lines the observation concerns; null when it concerns no single place.")] CodeLocationPayload? Location = null,
    [property: Description("When the observation was recorded, as an ISO 8601 time; null when unknown.")] DateTimeOffset? RecordedAt = null,
    [property: Description("When the concern was reproduced for this observation, as an ISO 8601 time; null when it was not or the time is unknown.")] DateTimeOffset? ReproductionDate = null,
    [property: Description("Who vouches for the observation, such as a person or a tool; null when unknown.")] string? SuppliedAuthority = null,
    [property: Description("Conditions that held when the observation was made; null when none were recorded.")] string? Preconditions = null,
    [property: Description("What the observation covers and what it leaves out; null when not stated.")] string? Scope = null);
