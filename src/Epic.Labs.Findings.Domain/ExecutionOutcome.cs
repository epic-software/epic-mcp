namespace Epic.Labs.Findings.Domain;

/// <summary>
/// Records execution facts independently of verification conclusions.
/// </summary>
public enum ExecutionOutcome
{
    /// <summary>
    /// The run reproduced the concern.
    /// </summary>
    Reproduced,
    /// <summary>
    /// The run did not reproduce the concern.
    /// </summary>
    NotReproduced,
    /// <summary>
    /// The run could not establish a result.
    /// </summary>
    Inconclusive,
    /// <summary>
    /// A prerequisite prevented execution.
    /// </summary>
    Blocked,
    /// <summary>
    /// Execution did not occur.
    /// </summary>
    NotRun
}
