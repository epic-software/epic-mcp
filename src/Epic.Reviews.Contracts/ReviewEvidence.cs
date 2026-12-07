using System.Collections.Immutable;
using System.ComponentModel;
using System.Text.Json.Serialization;

namespace Epic.Reviews.Contracts;

/// <summary>
/// Defines stable published observation states.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<FlagStatus>))]
public enum FlagStatus
{
    /// <summary>
    /// Allows an explicit local decision.
    /// </summary>
    Raised,
    /// <summary>
    /// References an established Finding.
    /// </summary>
    Accepted,
    /// <summary>
    /// Retains evidence without establishing a Finding.
    /// </summary>
    Dismissed
}

/// <summary>
/// Defines the display scale independently of retained historical labels.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<ReviewSeverity>))]
public enum ReviewSeverity
{
    /// <summary>
    /// Provides the display fallback for retained labels outside the supported scale.
    /// </summary>
    Medium,
    /// <summary>
    /// Identifies an authored Critical classification.
    /// </summary>
    Critical,
    /// <summary>
    /// Identifies an authored High classification.
    /// </summary>
    High,
    /// <summary>
    /// Identifies an authored Low classification.
    /// </summary>
    Low
}

/// <summary>
/// Preserves supplied authorship without inferring a workflow actor.
/// </summary>
/// <param name="DisplayName">Name of the person or tool that reported the concern.</param>
/// <param name="Initials">Short initials to show, or null.</param>
/// <param name="ExternalSubject">The reporter's identity in an outside system, or null.</param>
public sealed record Reporter(string DisplayName, string? Initials, string? ExternalSubject);

/// <summary>
/// Groups authored evidence; null inventories are unknown and empty inventories contain no retained items.
/// </summary>
/// <param name="Reporter">Who reported the concern, or null when not supplied.</param>
/// <param name="ClaimAssessment">What the evidence supports, what is inferred and what remains uncertain; null when not supplied.</param>
/// <param name="CodeExcerpts">Exact code excerpts in order; null when unknown, empty when there are none.</param>
/// <param name="ChainOfEvents">Ordered steps from trigger to consequence; null when unknown.</param>
/// <param name="Reproduction">The reproduction plan, runs and verification; null when none was supplied.</param>
/// <param name="Citations">Cited sources in order; null when unknown, empty when there are none.</param>
public sealed record ReviewEvidence(
    Reporter? Reporter,
    string? ClaimAssessment,
    ImmutableArray<CodeExcerpt>? CodeExcerpts,
    ImmutableArray<ChainStep>? ChainOfEvents,
    ReproductionEvidence? Reproduction,
    ImmutableArray<Citation>? Citations);

/// <summary>
/// Keeps imported display choices outside canonical evidence.
/// </summary>
/// <param name="PrimaryCodeExcerptId">ID of the code excerpt to show first, or null.</param>
/// <param name="ClaimRationale">Why the claim holds, as an imported review stated it; null when none.</param>
/// <param name="Likelihood">How likely the concern is, as an imported review stated it; null when none.</param>
public sealed record ReviewPresentation(string? PrimaryCodeExcerptId, string? ClaimRationale, string? Likelihood);

/// <summary>
/// Shares evidence between Findings and Flags without embedding their lifecycle.
/// </summary>
/// <param name="Id">ID of the evidence revision.</param>
/// <param name="RepositoryKey">Short key of the repository that scopes the revision ID.</param>
/// <param name="Title">Short title of the concern.</param>
/// <param name="Description">The concern and its consequence.</param>
/// <param name="Severity">How severe the concern is.</param>
/// <param name="Evidence">The authored evidence.</param>
/// <param name="Presentation">Display choices taken over from an imported review.</param>
public sealed record EvidenceRevision(
    string Id,
    string RepositoryKey,
    string Title,
    string Description,
    ReviewSeverity Severity,
    ReviewEvidence Evidence,
    ReviewPresentation Presentation);

/// <summary>
/// Connects a causal step to revision-scoped evidence.
/// </summary>
/// <param name="Description">What happens in this step.</param>
/// <param name="CodeExcerptId">ID of the code excerpt that shows the step, or null.</param>
public sealed record ChainStep(string Description, string? CodeExcerptId);

/// <summary>
/// Retains source identity and placement; a null start line means unknown numbering.
/// </summary>
/// <param name="Id">ID of the excerpt that chain steps refer to, or null.</param>
/// <param name="RepositoryKey">Short key of the repository that holds the file.</param>
/// <param name="Path">File path relative to the repository root.</param>
/// <param name="SourceLines">The line range as authored, such as 12-18; null for the whole file.</param>
/// <param name="StartLine">Line number of the first line of text, counted from 1; null when unknown.</param>
/// <param name="Text">The exact source text.</param>
/// <param name="Commit">Full Git commit SHA the excerpt was taken from.</param>
/// <param name="HighlightedRanges">Line ranges to highlight inside the excerpt.</param>
public sealed record CodeExcerpt(
    string? Id,
    string RepositoryKey,
    string Path,
    string? SourceLines,
    int? StartLine,
    string Text,
    string Commit,
    ImmutableArray<LineRange> HighlightedRanges);

/// <summary>
/// Uses positive inclusive source coordinates for imported highlights.
/// </summary>
/// <param name="StartLine">The first source line, one-based.</param>
/// <param name="EndLine">The last source line, inclusive.</param>
/// <remarks>This response record does not validate coordinates. Evidence admission owns validation.</remarks>
public sealed record LineRange(int StartLine, int EndLine);

/// <summary>
/// Preserves plan, executions and verification; null run history differs from no retained runs.
/// </summary>
/// <param name="Plan">Environment, preconditions, steps and expected result.</param>
/// <param name="Runs">Runs that took place, in order; null when the run history is unknown, empty when none ran.</param>
/// <param name="Verification">Verification observations; null when unknown.</param>
public sealed record ReproductionEvidence(
    string Plan,
    ImmutableArray<ExecutionEvidence>? Runs,
    ImmutableArray<VerificationEvidence>? Verification);

/// <summary>
/// Publishes execution outcomes through an explicit mapping.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<ExecutionStatus>))]
public enum ExecutionStatus
{
    /// <summary>
    /// Observed the reported behavior.
    /// </summary>
    Reproduced,
    /// <summary>
    /// Did not observe the reported behavior.
    /// </summary>
    NotReproduced,
    /// <summary>
    /// Could not establish an outcome.
    /// </summary>
    Inconclusive,
    /// <summary>
    /// Could not execute the plan.
    /// </summary>
    Blocked,
    /// <summary>
    /// Records an explicit absence of execution.
    /// </summary>
    NotRun
}

/// <summary>
/// Keeps observed output and attribution without fabricating either.
/// </summary>
/// <param name="Outcome">Result of the run.</param>
/// <param name="SuppliedBy">Who or what ran it, or null.</param>
/// <param name="Output">The exact output of the run, or null.</param>
public sealed record ExecutionEvidence(ExecutionStatus Outcome, string? SuppliedBy, string? Output);

/// <summary>
/// Preserves independently scoped verification and its provenance.
/// </summary>
/// <param name="Id">ID of the observation within the evidence.</param>
/// <param name="RevisionRepositoryKey">Repository key of the evidence revision the observation verifies.</param>
/// <param name="RevisionId">ID of the evidence revision the observation verifies.</param>
/// <param name="SourceRepositoryKey">Repository key of the source the observation was made against.</param>
/// <param name="SourceCommit">Full Git commit SHA the observation was made against.</param>
/// <param name="Outcome">What the verification concluded.</param>
/// <param name="Location">The file and lines the observation concerns, or null.</param>
/// <param name="RecordedAt">When the observation was recorded, as an ISO 8601 time; null when unknown.</param>
/// <param name="ReproductionDate">When the concern was reproduced, as an ISO 8601 time; null when unknown.</param>
/// <param name="SuppliedAuthority">Who vouches for the observation, or null.</param>
/// <param name="Preconditions">Conditions that held, or null.</param>
/// <param name="Scope">What the observation covers, or null.</param>
public sealed record VerificationEvidence(
    string Id,
    string RevisionRepositoryKey,
    string RevisionId,
    string SourceRepositoryKey,
    string SourceCommit,
    string Outcome,
    VerificationLocation? Location,
    DateTimeOffset? RecordedAt,
    DateTimeOffset? ReproductionDate,
    string? SuppliedAuthority,
    string? Preconditions,
    string? Scope);

/// <summary>
/// Preserves verification placement without assuming numeric range conventions.
/// </summary>
/// <param name="RepositoryKey">Short key of the repository that holds the file.</param>
/// <param name="Commit">Full Git commit SHA.</param>
/// <param name="Path">File path relative to the repository root.</param>
/// <param name="SourceLines">The line range as authored, or null for the whole file.</param>
public sealed record VerificationLocation(string RepositoryKey, string Commit, string Path, string? SourceLines);

/// <summary>
/// Keeps captured passages with their source.
/// </summary>
/// <param name="Reference">Where the source is: an address, a document name or a standard and section.</param>
/// <param name="Description">Why the source is relevant, or null.</param>
/// <param name="Captures">Exact passages taken from the source, or null.</param>
public sealed record Citation(string Reference, string? Description, ImmutableArray<Capture>? Captures);

/// <summary>
/// Retains an exact passage and optional attribution.
/// </summary>
/// <param name="Passage">Exact passage quoted from the source.</param>
/// <param name="SuppliedBy">Who or what supplied the passage, or null.</param>
public sealed record Capture(string Passage, string? SuppliedBy);
