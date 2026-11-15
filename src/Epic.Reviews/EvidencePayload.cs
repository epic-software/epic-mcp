using System.ComponentModel;
using Epic.Reviews.Domain;
using Epic.Reviews.Domain.Base;
using Epic.Reviews.Domain.Code;
using Epic.Reviews.Domain.Verification;

namespace Epic.Reviews;

/// <summary>
/// Pins the wire and storage shape of optional authored evidence independently of the domain types.
/// </summary>
public sealed record EvidencePayload(
    [property: Description("Reporter attribution when supplied by the source.")] ReporterPayload? Reporter = null,
    [property: Description("Exact relevant code with repository key, commit, file and line range. Give excerpts IDs to reference them from the chain of events.")] CodeExcerptPayload[]? CodeExcerpts = null,
    [property: Description("Explain what the evidence supports, what is inferred and what remains uncertain.")] string? ClaimAssessment = null,
    [property: Description("Ordered steps from the trigger to the consequence. Link each step to its code excerpt when available.")] ChainOfEventsStepPayload[]? ChainOfEvents = null,
    [property: Description("Preconditions, exact reproduction steps and expected behavior, plus observed results and outputs from runs that took place.")] ReproductionPayload? ReproductionReport = null,
    [property: Description("Relevant sources with exact captures and attribution when available.")] CitationPayload[]? Citations = null)
{
    /// <summary>
    /// Restores authored evidence through the domain invariants.
    /// </summary>
    /// <param name="title">A nonblank authored title.</param>
    /// <param name="shortDescription">A nonblank authored description.</param>
    /// <param name="severity">A supported severity label, compared without case.</param>
    /// <returns>Immutable evidence with null inventories preserved separately from empty inventories.</returns>
    /// <exception cref="ArgumentException">A required value, evidence entry, excerpt reference or execution outcome is invalid.</exception>
    /// <remarks>Does not fetch sources, execute reproduction steps or authenticate supplied attribution.</remarks>
    public ConcernContent ToContent(string title, string shortDescription, string severity) => new(
        title, shortDescription, new(severity), Reporter is null ? null : new(Reporter.DisplayName, Reporter.Initials, Reporter.ExternalSubject),
        Map(CodeExcerpts, x => new CodeExcerpt((x.Reference ?? throw new ArgumentException("An excerpt requires a source location.")).ToDomain(), x.Text, x.Id)),
        ClaimAssessment is null ? null : new(ClaimAssessment), ChainOfEvents is null ? null : new(Map(ChainOfEvents, x => new ChainOfEventsStep(x.Description, x.CodeExcerptId))!),
        ReproductionReport?.ToDomain(), Map(Citations, x => new Citation(x.Reference, x.Description,
            Map(x.Captures, c => new DocumentCapture(c.Passage, c.SuppliedBy)))));

    /// <summary>
    /// Projects retained evidence independently of the domain types.
    /// </summary>
    /// <param name="content">Non-null validated domain evidence.</param>
    /// <returns>A transport copy preserving inventory order, nulls and supplied provenance.</returns>
    public static EvidencePayload FromContent(ConcernContent content) => new(
        content.Reporter is { } reporter ? new(reporter.DisplayName, reporter.Initials, reporter.ExternalSubject) : null, content.CodeExcerpts?.Select(x => new CodeExcerptPayload(CodeLocationPayload.FromDomain(x.CodeReference), x.Text, x.Id)).ToArray(),
        content.ClaimAssessment?.Text, content.ChainOfEvents?.Steps.Select(x => new ChainOfEventsStepPayload(x.Description, x.CodeExcerptId)).ToArray(), ReproductionPayload.FromDomain(content.ReproductionReport),
        content.Citations?.Select(x => new CitationPayload(x.Reference, x.Description,
            x.Captures?.Select(c => new CapturePayload(c.Passage, c.SuppliedBy)).ToArray())).ToArray());

    /// <summary>
    /// Copies a transport inventory while preserving absent and empty as different states.
    /// </summary>
    /// <exception cref="ArgumentException">An input entry is null.</exception>
    internal static EvidenceList<T>? Map<TPayload, T>(TPayload[]? items, Func<TPayload, T> map) where T : notnull =>
        items is null ? null : new(items.Select(item => map(item ?? throw new ArgumentException("Evidence arrays require non-null entries."))));
}

/// <summary>
/// Retains a source location as caller-supplied text.
/// </summary>
public sealed record CodeLocationPayload(string RepositoryKey, string Commit, string Path, string? Lines = null)
{
    /// <summary>
    /// Restores the repository and commit scope of the location.
    /// </summary>
    public CodeReference ToDomain() => new(new(RepositoryKey), Commit, Path, Lines is null ? null : new(Lines));
    /// <summary>
    /// Preserves the repository and commit scope across serialization.
    /// </summary>
    public static CodeLocationPayload FromDomain(CodeReference value) =>
        new(value.RepositoryKey.Value, value.Commit, value.Path, value.Lines?.Value);
}

/// <summary>
/// Retains an ordered excerpt and its source location.
/// </summary>
public sealed record CodeExcerptPayload(CodeLocationPayload Reference, string Text, string? Id = null);

/// <summary>
/// Retains an ordered step and its optional revision-scoped excerpt identity.
/// </summary>
public sealed record ChainOfEventsStepPayload(string Description, string? CodeExcerptId = null);

/// <summary>
/// Retains an ordered citation and its optional captures.
/// </summary>
public sealed record CitationPayload(string Reference, string? Description = null, CapturePayload[]? Captures = null);

/// <summary>
/// Retains one captured passage and its optional attribution.
/// </summary>
public sealed record CapturePayload(string Passage, string? SuppliedBy = null);

/// <summary>
/// Retains the authored reproduction plan and ordered evidence.
/// </summary>
public sealed record ReproductionPayload(
    [property: Description("Include the environment, preconditions, commands or numbered steps, and expected result.")] string Plan,
    [property: Description("Report only observed executions with actual outcomes and outputs. Use an empty array if none ran and null if run history is unknown.")] ExecutionPayload[]? ExecutionRuns = null,
    [property: Description("Include verification observations with their source revision and provenance when available.")] ObservationPayload[]? Verification = null)
{
    /// <summary>
    /// Admits the plan and supplied execution or verification evidence without running checks.
    /// </summary>
    internal ReproductionReport ToDomain() => new(Plan,
        EvidencePayload.Map(ExecutionRuns, x => new ExecutionRun(x.ToOutcome(), x.SuppliedBy, x.Output)),
        EvidencePayload.Map(Verification, x => x.ToDomain()));

    /// <summary>
    /// Projects retained reproduction evidence, preserving an absent report and absent inventories.
    /// </summary>
    internal static ReproductionPayload? FromDomain(ReproductionReport? value) => value is null ? null : new(
        value.Plan, value.ExecutionRuns?.Select(x => new ExecutionPayload(x.Outcome.ToString(), x.SuppliedBy, x.Output)).ToArray(),
        value.Verification?.Select(ObservationPayload.FromDomain).ToArray());
}

/// <summary>
/// Retains the authored outcome and exact execution output.
/// </summary>
public sealed record ExecutionPayload(string Outcome, string? SuppliedBy = null, string? Output = null)
{
    /// <summary>
    /// Requires an exact defined execution outcome name, including case, before domain admission.
    /// </summary>
    /// <exception cref="ArgumentException">The outcome is numeric, undefined or not spelled exactly as a declared enum name.</exception>
    internal ExecutionOutcome ToOutcome() =>
        Enum.TryParse<ExecutionOutcome>(Outcome, out ExecutionOutcome outcome) && outcome.ToString() == Outcome && Enum.IsDefined(outcome)
            ? outcome
            : throw new ArgumentException("Invalid execution outcome.", nameof(Outcome));
}

/// <summary>
/// Retains supplied reporter attribution independently of the Finding owner.
/// </summary>
public sealed record ReporterPayload(string DisplayName, string? Initials = null, string? ExternalSubject = null);

/// <summary>
/// Retains an observation supplied as revision evidence.
/// </summary>
public sealed record ObservationPayload(string Id, string RevisionRepositoryKey, string RevisionId,
    string SourceRepositoryKey, string SourceCommit, string Outcome, CodeLocationPayload? Location = null,
    DateTimeOffset? RecordedAt = null, DateTimeOffset? ReproductionDate = null,
    string? SuppliedAuthority = null, string? Preconditions = null, string? Scope = null)
{
    /// <summary>
    /// Admits independently scoped verification evidence and checks that any placement matches its source pin.
    /// </summary>
    internal VerificationObservation ToDomain() => new(new(Id), new(new(new(RevisionRepositoryKey)), new(RevisionId)),
        new(new(SourceRepositoryKey), SourceCommit, Location?.ToDomain()), new(Outcome),
        RecordedAt, ReproductionDate, SuppliedAuthority, Preconditions, Scope);

    /// <summary>
    /// Preserves examined source, assessed revision and original observation provenance in transport form.
    /// </summary>
    internal static ObservationPayload FromDomain(VerificationObservation value) => new(
        value.Id.Value, value.ConcernContentRevisionId.Scope.RepositoryKey.Value, value.ConcernContentRevisionId.RevisionId.Value,
        value.SourcePin.RepositoryKey.Value, value.SourcePin.Commit, value.Outcome.Value,
        value.SourcePin.CodeReference is { } location ? CodeLocationPayload.FromDomain(location) : null,
        value.RecordedAt, value.ReproductionDate, value.SuppliedAuthority, value.Preconditions, value.Scope);
}
