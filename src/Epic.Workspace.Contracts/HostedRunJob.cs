namespace Epic.Workspace.Contracts;

/// <summary>
/// Describes one job of an attempt of an automated run.
/// </summary>
/// <remarks>
/// An optional fact is null when the provider states none or one that is not usable, by the rules of
/// <see cref="HostedRun"/>. <see cref="Name"/> holds at most 1,024 UTF-16 units, <see cref="Status"/> and
/// <see cref="Conclusion"/> at most 100. Equality compares <see cref="Steps"/> by reference, so two jobs with the same
/// steps in two arrays are not equal.
/// </remarks>
/// <param name="Id">The provider's stable ID of the job.</param>
public sealed record HostedRunJob(long Id)
{
    /// <summary>
    /// The number of the attempt the job ran in, from 1, or null when the provider states none. It is lower than
    /// <see cref="HostedRun.Attempt"/> for a job that was not run again, whose outcome is then that of the earlier attempt.
    /// </summary>
    public long? Attempt { get; init; }

    /// <summary>
    /// The name of the job.
    /// </summary>
    public string? Name { get; init; }

    /// <summary>
    /// How far the job is, for example <c>queued</c>, <c>in_progress</c> or <c>completed</c>. The provider can add values.
    /// </summary>
    public string? Status { get; init; }

    /// <summary>
    /// How the job ended, for example <c>success</c>, <c>failure</c> or <c>skipped</c>. Null while it has not ended.
    /// The provider can add values.
    /// </summary>
    public string? Conclusion { get; init; }

    /// <summary>
    /// When the job started.
    /// </summary>
    public DateTimeOffset? StartedAt { get; init; }

    /// <summary>
    /// When the job ended.
    /// </summary>
    public DateTimeOffset? CompletedAt { get; init; }

    /// <summary>
    /// The steps of the job in the order of the provider. Empty when the provider states none.
    /// </summary>
    public HostedRunStep[] Steps { get; init; } = [];
}
