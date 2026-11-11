using Epic.Labs.Findings.Domain.Flag;

namespace Epic.Labs.Findings.Domain;

/// <summary>
/// Keeps direct creation distinct from acceptance without fabricating a Flag or decision.
/// </summary>
/// <remarks>Immutable and safe for concurrent reads. A null FlagId denotes direct creation.</remarks>
public sealed record FindingOrigin
{
    /// <summary>
    /// Identifies the originating Flag only when acceptance established this concern.
    /// </summary>
    public FlagId? FlagId { get; }
    /// <summary>
    /// Represents creation without an originating Flag.
    /// </summary>
    public static FindingOrigin Direct { get; } = new((FlagId?)null);

    private FindingOrigin(FlagId? flagId) => FlagId = flagId;

    /// <summary>
    /// Records an actual accepted Flag without conflating its identity with the Finding.
    /// </summary>
    /// <param name="flagId">Non-null accepted Flag identity.</param>
    /// <returns>An immutable origin value.</returns>
    /// <exception cref="ArgumentNullException">The Flag identity is null.</exception>
    public static FindingOrigin FromAcceptedFlag(FlagId flagId) => new(flagId ?? throw new ArgumentNullException(nameof(flagId)));
}
