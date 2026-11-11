using Epic.Labs.Findings.Domain.Verification;

namespace Epic.Labs.Findings.Domain;

/// <summary>
/// Keeps a plan distinct from execution and verification evidence.
/// </summary>
/// <remarks>Immutable and safe for concurrent reads. Authored text is retained without normalization.</remarks>
public sealed record ReproductionReport
{
    /// <summary>
    /// Nonblank authored plan, not proof of execution.
    /// </summary>
    public string Plan { get; }
    /// <summary>
    /// Null means unavailable provenance; empty means no runs retained.
    /// </summary>
    public EvidenceList<ExecutionRun>? ExecutionRuns { get; }
    /// <summary>
    /// Optional referenced observations; null and empty remain distinct.
    /// </summary>
    public EvidenceList<VerificationObservation>? Verification { get; }

    /// <summary>
    /// Preserves supplied facts and rejects structurally incomplete input.
    /// </summary>
    /// <param name="plan">Nonblank authored plan, not proof of execution.</param>
    /// <param name="executionRuns">Null means unavailable provenance; empty means no runs retained.</param>
    /// <param name="verification">Optional referenced observations; null and empty remain distinct.</param>
    /// <exception cref="ArgumentException">A required value is absent or related source values disagree.</exception>
    public ReproductionReport(string plan, EvidenceList<ExecutionRun>? executionRuns = null, EvidenceList<VerificationObservation>? verification = null)
    {
        Plan = DomainGuard.Text(plan, nameof(plan));
        ExecutionRuns = executionRuns;
        Verification = verification;

    }
}
