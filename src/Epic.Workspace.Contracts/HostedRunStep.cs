namespace Epic.Workspace.Contracts;

/// <summary>
/// Describes one step of a job of an automated run.
/// </summary>
/// <remarks>
/// A fact is null when the provider states none or one that is not usable, by the rules of <see cref="HostedRun"/>.
/// <see cref="Name"/> holds at most 1,024 UTF-16 units, <see cref="Status"/> and <see cref="Conclusion"/> at most 100.
/// </remarks>
public sealed record HostedRunStep
{
    /// <summary>
    /// The name of the step.
    /// </summary>
    public string? Name { get; init; }

    /// <summary>
    /// How far the step is, for example <c>queued</c>, <c>in_progress</c> or <c>completed</c>. The provider can add values.
    /// </summary>
    public string? Status { get; init; }

    /// <summary>
    /// How the step ended, for example <c>success</c>, <c>failure</c> or <c>skipped</c>. Null while it has not ended.
    /// The provider can add values.
    /// </summary>
    public string? Conclusion { get; init; }

    /// <summary>
    /// When the step started.
    /// </summary>
    public DateTimeOffset? StartedAt { get; init; }

    /// <summary>
    /// When the step ended.
    /// </summary>
    public DateTimeOffset? CompletedAt { get; init; }
}
