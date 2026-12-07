using System.Text.Json.Serialization;

namespace Epic.Reviews.Contracts;

/// <summary>
/// Names terminal verdicts independently of domain enum names.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<FlagVerdict>))]
public enum FlagVerdict
{
    /// <summary>
    /// Establishes a Finding from raised evidence.
    /// </summary>
    Accepted,
    /// <summary>
    /// Retains the observation without establishing a Finding.
    /// </summary>
    Dismissed
}

/// <summary>
/// Pins explicit intent to the evidence the reviewer saw; the host supplies decision attribution.
/// </summary>
/// <param name="WorkspaceId">The workspace whose registered repositories admit the Flag.</param>
/// <param name="FlagId">The retained Flag identity.</param>
/// <param name="ExpectedRevisionId">The exact evidence revision the reviewer loaded.</param>
/// <param name="Verdict">The requested terminal state.</param>
/// <param name="DecidedBy">The host-supplied reviewer attribution.</param>
public sealed record DecideFlag(Guid WorkspaceId, string FlagId, string ExpectedRevisionId, FlagVerdict Verdict, string DecidedBy);

/// <summary>
/// Returns original provenance on replay; FindingId is present only for acceptance.
/// </summary>
/// <param name="FlagId">Retained ID of the decided Flag.</param>
/// <param name="Verdict">Accepted or Dismissed.</param>
/// <param name="FindingId">Retained ID of the Finding an acceptance established; null for a dismissal.</param>
/// <param name="DecidedBy">Who decided.</param>
/// <param name="DecidedAt">When the decision was made, as an ISO 8601 time.</param>
public sealed record FlagDecisionReceipt(
    string FlagId,
    FlagVerdict Verdict,
    string? FindingId,
    string DecidedBy,
    DateTimeOffset DecidedAt);

/// <summary>
/// Owns decision policy independently of storage and transport.
/// </summary>
public interface IFlagDecisionService
{
    /// <summary>
    /// Returns the committed receipt for the same verdict and reviewed revision; conflicting intent is rejected.
    /// </summary>
    /// <param name="command">The workspace, Flag identity, reviewed evidence revision, explicit verdict and nonblank decision attribution.</param>
    /// <param name="cancellationToken">Cancels admission and storage before commit.</param>
    /// <returns>The committed receipt. A replay preserves the original decision actor, time and Finding identity.</returns>
    /// <exception cref="ArgumentNullException">The command is null.</exception>
    /// <exception cref="ReviewValidationException">
    /// The workspace, Flag identity, reviewed revision, verdict or attribution is invalid, or the decision clock precedes the Flag's raise time.
    /// </exception>
    /// <exception cref="OperationCanceledException">Cancellation is requested.</exception>
    /// <exception cref="FlagNotFoundException">The Flag is absent from the selected workspace.</exception>
    /// <exception cref="FlagDecisionConflictException">The Flag already has the opposite verdict.</exception>
    /// <exception cref="ReviewConflictException">The reviewed revision differs from the evidence retained under the write lock.</exception>
    /// <exception cref="ReviewStorageException">Storage is unavailable or the commit outcome requires reconciliation with the same verdict.</exception>
    Task<FlagDecisionReceipt> DecideAsync(DecideFlag command, CancellationToken cancellationToken);
}

/// <summary>
/// Keeps missing and foreign Flags indistinguishable at the access boundary.
/// </summary>
/// <param name="flagId">The Flag identity the caller selected.</param>
public sealed class FlagNotFoundException(string flagId)
    : ReviewNotFoundException($"Flag '{flagId}' does not exist in the selected workspace.")
{
    /// <summary>
    /// Names the Flag the caller selected.
    /// </summary>
    public string FlagId { get; } = flagId;
}

/// <summary>
/// Distinguishes a terminal verdict conflict from a storage failure.
/// </summary>
/// <param name="flagId">The Flag identity the caller selected.</param>
public sealed class FlagDecisionConflictException(string flagId)
    : ReviewConflictException($"Flag '{flagId}' already has a different decision.")
{
    /// <summary>
    /// Names the Flag whose retained verdict differs.
    /// </summary>
    public string FlagId { get; } = flagId;
}
