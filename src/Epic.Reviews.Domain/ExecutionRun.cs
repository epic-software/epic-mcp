namespace Epic.Reviews.Domain;

/// <summary>
/// Retains a run outcome without synthesizing verification from a plan.
/// </summary>
/// <remarks>Immutable and safe for concurrent reads. Authored text is retained without normalization.</remarks>
public sealed record ExecutionRun
{
    /// <summary>
    /// One of the five retained execution outcomes.
    /// </summary>
    public ExecutionOutcome Outcome { get; }
    /// <summary>
    /// Optional independently supplied execution attribution.
    /// </summary>
    public string? SuppliedBy { get; }
    /// <summary>
    /// Optional exact output; null and empty remain distinct.
    /// </summary>
    public string? Output { get; }

    /// <summary>
    /// Records an execution outcome and optional captured output without running the plan.
    /// </summary>
    /// <param name="outcome">One of the five retained execution outcomes.</param>
    /// <param name="suppliedBy">Optional independently supplied execution attribution.</param>
    /// <param name="output">Optional exact output; null and empty remain distinct.</param>
    /// <exception cref="ArgumentOutOfRangeException">The outcome is not a defined <see cref="ExecutionOutcome"/> value.</exception>
    public ExecutionRun(ExecutionOutcome outcome, string? suppliedBy = null, string? output = null)
    {
        Outcome = outcome;
        SuppliedBy = suppliedBy;
        Output = output;
        if (!Enum.IsDefined(outcome))
        {
            throw new ArgumentOutOfRangeException(nameof(outcome));
        }
    }
}
