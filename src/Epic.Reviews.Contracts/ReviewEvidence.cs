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
public sealed record Reporter(
    [property: Description("Name of the person or tool that reported the concern.")] string DisplayName,
    [property: Description("Short initials to show, or null.")] string? Initials,
    [property: Description("The reporter's identity in an outside system, or null.")] string? ExternalSubject);

/// <summary>
/// Groups authored evidence; null inventories are unknown and empty inventories contain no retained items.
/// </summary>
public sealed record ReviewEvidence(
    [property: Description("Who reported the concern, or null when not supplied.")] Reporter? Reporter,
    [property: Description("What the evidence supports, what is inferred and what remains uncertain; null when not supplied.")] string? ClaimAssessment,
    [property: Description("Exact code excerpts in order; null when unknown, empty when there are none.")] ImmutableArray<CodeExcerpt>? CodeExcerpts,
    [property: Description("Ordered steps from trigger to consequence; null when unknown.")] ImmutableArray<ChainStep>? ChainOfEvents,
    [property: Description("The reproduction plan, runs and verification; null when none was supplied.")] ReproductionEvidence? Reproduction,
    [property: Description("Cited sources in order; null when unknown, empty when there are none.")] ImmutableArray<Citation>? Citations);

/// <summary>
/// Keeps imported display choices outside canonical evidence.
/// </summary>
public sealed record ReviewPresentation(
    [property: Description("ID of the code excerpt to show first, or null.")] string? PrimaryCodeExcerptId,
    [property: Description("Why the claim holds, as an imported review stated it; null when none.")] string? ClaimRationale,
    [property: Description("How likely the concern is, as an imported review stated it; null when none.")] string? Likelihood);

/// <summary>
/// Shares evidence between Findings and Flags without embedding their lifecycle.
/// </summary>
public sealed record EvidenceRevision(
    [property: Description("ID of the evidence revision.")] string Id,
    [property: Description("Short key of the repository that scopes the revision ID.")] string RepositoryKey,
    [property: Description("Short title of the concern.")] string Title,
    [property: Description("The concern and its consequence.")] string Description,
    [property: Description("How severe the concern is.")] ReviewSeverity Severity,
    [property: Description("The authored evidence.")] ReviewEvidence Evidence,
    [property: Description("Display choices taken over from an imported review.")] ReviewPresentation Presentation);

/// <summary>
/// Connects a causal step to revision-scoped evidence.
/// </summary>
public sealed record ChainStep(
    [property: Description("What happens in this step.")] string Description,
    [property: Description("ID of the code excerpt that shows the step, or null.")] string? CodeExcerptId);

/// <summary>
/// Retains source identity and placement; a null start line means unknown numbering.
/// </summary>
public sealed record CodeExcerpt(
    [property: Description("ID of the excerpt that chain steps refer to, or null.")] string? Id,
    [property: Description("Short key of the repository that holds the file.")] string RepositoryKey,
    [property: Description("File path relative to the repository root.")] string Path,
    [property: Description("The line range as authored, such as 12-18; null for the whole file.")] string? SourceLines,
    [property: Description("Line number of the first line of text, counted from 1; null when unknown.")] int? StartLine,
    [property: Description("The exact source text.")] string Text,
    [property: Description("Full Git commit SHA the excerpt was taken from.")] string Commit,
    [property: Description("Line ranges to highlight inside the excerpt.")] ImmutableArray<LineRange> HighlightedRanges);

/// <summary>
/// Uses positive inclusive source coordinates for imported highlights.
/// </summary>
/// <param name="StartLine">The first source line, one-based.</param>
/// <param name="EndLine">The last source line, inclusive.</param>
/// <remarks>This response record does not validate coordinates. Evidence admission owns validation.</remarks>
public sealed record LineRange(
    [property: Description("First line, counted from 1.")] int StartLine,
    [property: Description("Last line, inclusive.")] int EndLine);

/// <summary>
/// Preserves plan, executions and verification; null run history differs from no retained runs.
/// </summary>
public sealed record ReproductionEvidence(
    [property: Description("Environment, preconditions, steps and expected result.")] string Plan,
    [property: Description("Runs that took place, in order; null when the run history is unknown, empty when none ran.")] ImmutableArray<ExecutionEvidence>? Runs,
    [property: Description("Verification observations; null when unknown.")] ImmutableArray<VerificationEvidence>? Verification);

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
public sealed record ExecutionEvidence(
    [property: Description("Result of the run.")] ExecutionStatus Outcome,
    [property: Description("Who or what ran it, or null.")] string? SuppliedBy,
    [property: Description("The exact output of the run, or null.")] string? Output);

/// <summary>
/// Preserves independently scoped verification and its provenance.
/// </summary>
public sealed record VerificationEvidence(
    [property: Description("ID of the observation within the evidence.")] string Id,
    [property: Description("Repository key of the evidence revision the observation verifies.")] string RevisionRepositoryKey,
    [property: Description("ID of the evidence revision the observation verifies.")] string RevisionId,
    [property: Description("Repository key of the source the observation was made against.")] string SourceRepositoryKey,
    [property: Description("Full Git commit SHA the observation was made against.")] string SourceCommit,
    [property: Description("What the verification concluded.")] string Outcome,
    [property: Description("The file and lines the observation concerns, or null.")] VerificationLocation? Location,
    [property: Description("When the observation was recorded, as an ISO 8601 time; null when unknown.")] DateTimeOffset? RecordedAt,
    [property: Description("When the concern was reproduced, as an ISO 8601 time; null when unknown.")] DateTimeOffset? ReproductionDate,
    [property: Description("Who vouches for the observation, or null.")] string? SuppliedAuthority,
    [property: Description("Conditions that held, or null.")] string? Preconditions,
    [property: Description("What the observation covers, or null.")] string? Scope);

/// <summary>
/// Preserves verification placement without assuming numeric range conventions.
/// </summary>
public sealed record VerificationLocation(
    [property: Description("Short key of the repository that holds the file.")] string RepositoryKey,
    [property: Description("Full Git commit SHA.")] string Commit,
    [property: Description("File path relative to the repository root.")] string Path,
    [property: Description("The line range as authored, or null for the whole file.")] string? SourceLines);

/// <summary>
/// Keeps captured passages with their source.
/// </summary>
public sealed record Citation(
    [property: Description("Where the source is: an address, a document name or a standard and section.")] string Reference,
    [property: Description("Why the source is relevant, or null.")] string? Description,
    [property: Description("Exact passages taken from the source, or null.")] ImmutableArray<Capture>? Captures);

/// <summary>
/// Retains an exact passage and optional attribution.
/// </summary>
public sealed record Capture(
    [property: Description("Exact passage quoted from the source.")] string Passage,
    [property: Description("Who or what supplied the passage, or null.")] string? SuppliedBy);
