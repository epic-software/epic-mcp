namespace Epic.Designer.Data.EntityFramework.Rows;

/// <summary>
/// Retains the result of a completed scenario creation inside its workspace and context.
/// </summary>
internal sealed class ScenarioCreationRow
{
    /// <summary>
    /// Gets the workspace that owns the scenario.
    /// </summary>
    public Guid WorkspaceId { get; init; }

    /// <summary>
    /// Gets the context of the scenario.
    /// </summary>
    public required string DomainId { get; init; }

    /// <summary>
    /// Gets the retry identity chosen by the caller.
    /// </summary>
    public Guid IdempotencyKey { get; init; }

    /// <summary>
    /// Gets the scenario created by this request.
    /// </summary>
    public required string ScenarioId { get; init; }

    /// <summary>
    /// Gets the SHA-256 fingerprint of the original request.
    /// </summary>
    public required string Fingerprint { get; init; }

    /// <summary>
    /// Gets the original receipt as JSON so later scenario edits cannot change a replay.
    /// </summary>
    public required string Receipt { get; init; }
}
