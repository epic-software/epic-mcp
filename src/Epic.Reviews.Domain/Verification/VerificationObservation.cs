using Epic.Reviews.Domain.Code;

namespace Epic.Reviews.Domain.Verification;

/// <summary>
/// Retains one conclusion about a concern revision and examined source state.
/// </summary>
/// <remarks>Immutable referenced evidence, not a Finding-owned child. Safe for concurrent reads. Source admission and correction provenance belong to the recording application.</remarks>
public sealed record VerificationObservation
{
    /// <summary>
    /// Stable identity; later observations use another identity.
    /// </summary>
    public VerificationObservationId Id { get; }
    /// <summary>
    /// Repository-qualified concern revision assessed.
    /// </summary>
    public RevisionReference ConcernContentRevisionId { get; }
    /// <summary>
    /// Examined repository and commit, with optional placement.
    /// </summary>
    public SourcePin SourcePin { get; }
    /// <summary>
    /// Authored conclusion; no approved outcome vocabulary is assumed.
    /// </summary>
    public VerificationOutcome Outcome { get; }
    /// <summary>
    /// Optional original observation time and offset.
    /// </summary>
    public DateTimeOffset? RecordedAt { get; }
    /// <summary>
    /// Optional supplied reproduction time and offset.
    /// </summary>
    public DateTimeOffset? ReproductionDate { get; }
    /// <summary>
    /// Optional verification authority, not inferred from Reporter.
    /// </summary>
    public string? SuppliedAuthority { get; }
    /// <summary>
    /// Optional exact preconditions.
    /// </summary>
    public string? Preconditions { get; }
    /// <summary>
    /// Optional exact scope and limitations.
    /// </summary>
    public string? Scope { get; }

    /// <summary>
    /// Captures a supplied conclusion and its provenance without performing verification.
    /// </summary>
    /// <param name="id">Stable identity; later observations use another identity.</param>
    /// <param name="concernContentRevisionId">Repository-qualified concern revision assessed.</param>
    /// <param name="sourcePin">Examined repository and commit, with optional placement.</param>
    /// <param name="outcome">Authored conclusion; no approved outcome vocabulary is assumed.</param>
    /// <param name="recordedAt">Optional original observation time and offset.</param>
    /// <param name="reproductionDate">Optional supplied reproduction time and offset.</param>
    /// <param name="suppliedAuthority">Optional verification authority, not inferred from Reporter.</param>
    /// <param name="preconditions">Optional exact preconditions.</param>
    /// <param name="scope">Optional exact scope and limitations.</param>
    /// <exception cref="ArgumentNullException">The identity, revision reference, source pin or outcome is null.</exception>
    /// <remarks>
    /// The assessed revision and examined source can have different repository scopes. This constructor
    /// does not authorize access, validate timestamp order or establish that reproduction occurred.
    /// </remarks>
    public VerificationObservation(VerificationObservationId id, RevisionReference concernContentRevisionId, SourcePin sourcePin, VerificationOutcome outcome, DateTimeOffset? recordedAt = null, DateTimeOffset? reproductionDate = null, string? suppliedAuthority = null, string? preconditions = null, string? scope = null)
    {
        Id = id ?? throw new ArgumentNullException(nameof(id));
        ConcernContentRevisionId = concernContentRevisionId ?? throw new ArgumentNullException(nameof(concernContentRevisionId));
        SourcePin = sourcePin ?? throw new ArgumentNullException(nameof(sourcePin));
        Outcome = outcome ?? throw new ArgumentNullException(nameof(outcome));
        RecordedAt = recordedAt;
        ReproductionDate = reproductionDate;
        SuppliedAuthority = suppliedAuthority;
        Preconditions = preconditions;
        Scope = scope;

    }
}
