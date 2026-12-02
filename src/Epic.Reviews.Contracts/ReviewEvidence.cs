using System.Collections.Immutable;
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
public sealed record Reporter(string DisplayName, string? Initials, string? ExternalSubject);

/// <summary>
/// Groups authored evidence; null inventories are unknown and empty inventories contain no retained items.
/// </summary>
public sealed record ReviewEvidence(Reporter? Reporter, string? ClaimAssessment, ImmutableArray<CodeExcerpt>? CodeExcerpts,
    ImmutableArray<ChainStep>? ChainOfEvents, ReproductionEvidence? Reproduction, ImmutableArray<Citation>? Citations);

/// <summary>
/// Keeps imported display choices outside canonical evidence.
/// </summary>
public sealed record ReviewPresentation(string? PrimaryCodeExcerptId, string? ClaimRationale, string? Likelihood);

/// <summary>
/// Shares evidence between Findings and Flags without embedding their lifecycle.
/// </summary>
public sealed record EvidenceRevision(string Id, string RepositoryKey, string Title, string Description,
    ReviewSeverity Severity, ReviewEvidence Evidence, ReviewPresentation Presentation);

/// <summary>
/// Connects a causal step to revision-scoped evidence.
/// </summary>
public sealed record ChainStep(string Description, string? CodeExcerptId);

/// <summary>
/// Retains source identity and placement; a null start line means unknown numbering.
/// </summary>
public sealed record CodeExcerpt(string? Id, string RepositoryKey, string Path, string? SourceLines, int? StartLine,
    string Text, string Commit, ImmutableArray<LineRange> HighlightedRanges);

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
public sealed record ReproductionEvidence(string Plan, ImmutableArray<ExecutionEvidence>? Runs, ImmutableArray<VerificationEvidence>? Verification);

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
public sealed record ExecutionEvidence(ExecutionStatus Outcome, string? SuppliedBy, string? Output);

/// <summary>
/// Preserves independently scoped verification and its provenance.
/// </summary>
public sealed record VerificationEvidence(string Id, string RevisionRepositoryKey, string RevisionId,
    string SourceRepositoryKey, string SourceCommit, string Outcome, VerificationLocation? Location,
    DateTimeOffset? RecordedAt, DateTimeOffset? ReproductionDate, string? SuppliedAuthority, string? Preconditions, string? Scope);

/// <summary>
/// Preserves verification placement without assuming numeric range conventions.
/// </summary>
public sealed record VerificationLocation(string RepositoryKey, string Commit, string Path, string? SourceLines);

/// <summary>
/// Keeps captured passages with their source.
/// </summary>
public sealed record Citation(string Reference, string? Description, ImmutableArray<Capture>? Captures);

/// <summary>
/// Retains an exact passage and optional attribution.
/// </summary>
public sealed record Capture(string Passage, string? SuppliedBy);
