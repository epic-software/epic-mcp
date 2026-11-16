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
/// Carries explicit intent; the host supplies decision attribution.
/// </summary>
public sealed record DecideFlag(Guid WorkspaceId, string FlagId, FlagVerdict Verdict, string DecidedBy);

/// <summary>
/// Returns original provenance on replay; FindingId is present only for acceptance.
/// </summary>
public sealed record FlagDecisionReceipt(string FlagId, FlagVerdict Verdict, string? FindingId, string DecidedBy, DateTimeOffset DecidedAt);

/// <summary>
/// Owns decision policy independently of storage and transport.
/// </summary>
public interface IFlagDecisionService
{
    /// <summary>
    /// Returns the committed receipt for identical verdicts; opposing verdicts conflict.
    /// </summary>
    /// <param name="command">The workspace, retained Flag identity, explicit verdict and nonblank decision attribution.</param>
    /// <param name="cancellationToken">Cancels admission and storage before commit.</param>
    /// <returns>The committed receipt. A replay preserves the original decision actor, time and Finding identity.</returns>
    /// <exception cref="ArgumentNullException">The command is null.</exception>
    /// <exception cref="ReviewValidationException">
    /// The workspace, Flag identity, verdict or attribution is invalid, or the decision clock precedes the Flag's raise time.
    /// </exception>
    /// <exception cref="OperationCanceledException">Cancellation is requested.</exception>
    /// <exception cref="FlagNotFoundException">The Flag is absent from the selected workspace.</exception>
    /// <exception cref="FlagDecisionConflictException">The Flag already has the opposite verdict.</exception>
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
