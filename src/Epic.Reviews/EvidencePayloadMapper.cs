using Epic.Reviews.Contracts.Evidence;
using Epic.Reviews.Domain;
using Epic.Reviews.Domain.Base;
using Epic.Reviews.Domain.Code;
using Epic.Reviews.Domain.Verification;

namespace Epic.Reviews;

/// <summary>
/// Keeps transport records independent of the domain while preserving authored evidence on admission and reads.
/// </summary>
public static class EvidencePayloadMapper
{
    /// <summary>
    /// Admits supplied evidence through domain invariants without fetching sources or executing checks.
    /// </summary>
    /// <param name="payload">The caller's evidence, including unknown or explicitly empty inventories.</param>
    /// <param name="title">The authored concern title.</param>
    /// <param name="shortDescription">The authored concern and consequence.</param>
    /// <param name="severity">The severity label to validate.</param>
    /// <returns>Validated evidence preserving supplied order and provenance.</returns>
    /// <exception cref="ReviewRuleException">A required field, entry, source pin or evidence relationship is invalid.</exception>
    public static ConcernContent ToContent(EvidencePayload payload, string title, string shortDescription, string severity) => new(
        title, shortDescription, new(severity), payload.Reporter is null ? null : new(payload.Reporter.DisplayName, payload.Reporter.Initials, payload.Reporter.ExternalSubject),
        Map(payload.CodeExcerpts, excerpt => new CodeExcerpt(ToDomain(excerpt.Reference ?? throw new ReviewRuleException("An excerpt requires a source location.", nameof(excerpt.Reference))), excerpt.Text, excerpt.Id)),
        payload.ClaimAssessment is null ? null : new(payload.ClaimAssessment), payload.ChainOfEvents is null ? null : new(Map(payload.ChainOfEvents, step => new ChainOfEventsStep(step.Description, step.CodeExcerptId))!),
        payload.ReproductionReport is { } reproduction ? ToDomain(reproduction) : null,
        Map(payload.Citations, citation => new Citation(citation.Reference, citation.Description,
            Map(citation.Captures, capture => new DocumentCapture(capture.Passage, capture.SuppliedBy)))));

    /// <summary>
    /// Projects retained evidence without exposing domain types on the public boundary.
    /// </summary>
    /// <param name="content">Validated retained evidence.</param>
    /// <returns>A transport copy preserving absent inventories, order and supplied provenance.</returns>
    public static EvidencePayload FromContent(ConcernContent content) => new(
        content.Reporter is { } reporter ? new(reporter.DisplayName, reporter.Initials, reporter.ExternalSubject) : null,
        content.CodeExcerpts?.Select(excerpt => new CodeExcerptPayload(FromDomain(excerpt.CodeReference), excerpt.Text, excerpt.Id)).ToArray(),
        content.ClaimAssessment?.Text,
        content.ChainOfEvents?.Steps.Select(step => new ChainOfEventsStepPayload(step.Description, step.CodeExcerptId)).ToArray(),
        FromDomain(content.ReproductionReport),
        content.Citations?.Select(citation => new CitationPayload(citation.Reference, citation.Description,
            citation.Captures?.Select(capture => new CapturePayload(capture.Passage, capture.SuppliedBy)).ToArray())).ToArray());

    /// <summary>
    /// Admits repository and commit scope through the source-location value objects.
    /// </summary>
    /// <param name="payload">The caller's source location.</param>
    /// <returns>A validated source reference.</returns>
    /// <exception cref="ReviewRuleException">The source location is invalid.</exception>
    public static CodeReference ToDomain(CodeLocationPayload payload) =>
        new(new(payload.RepositoryKey), payload.Commit, payload.Path, payload.Lines is null ? null : new(payload.Lines));

    /// <summary>
    /// Preserves the repository and commit scope across serialization.
    /// </summary>
    /// <param name="value">The validated source reference.</param>
    /// <returns>The public source-location fields.</returns>
    public static CodeLocationPayload FromDomain(CodeReference value) =>
        new(value.RepositoryKey.Value, value.Commit, value.Path, value.Lines?.Value);

    private static EvidenceList<T>? Map<TPayload, T>(TPayload[]? items, Func<TPayload, T> map) where T : notnull =>
        items is null ? null : new(items.Select(item => map(item ?? throw new ReviewRuleException("Evidence arrays require non-null entries."))));

    private static ReproductionReport ToDomain(ReproductionPayload payload) => new(payload.Plan,
        Map(payload.ExecutionRuns, run => new ExecutionRun(ToOutcome(run), run.SuppliedBy, run.Output)),
        Map(payload.Verification, ToDomain));

    private static ReproductionPayload? FromDomain(ReproductionReport? value) => value is null ? null : new(
        value.Plan, value.ExecutionRuns?.Select(run => new ExecutionPayload(run.Outcome.ToString(), run.SuppliedBy, run.Output)).ToArray(),
        value.Verification?.Select(FromDomain).ToArray());

    private static ExecutionOutcome ToOutcome(ExecutionPayload payload) =>
        Enum.TryParse<ExecutionOutcome>(payload.Outcome, out ExecutionOutcome outcome) && outcome.ToString() == payload.Outcome && Enum.IsDefined(outcome)
            ? outcome
            : throw new ReviewRuleException("Invalid execution outcome.", nameof(payload.Outcome));

    private static VerificationObservation ToDomain(ObservationPayload payload) => new(new(payload.Id), new(new(new(payload.RevisionRepositoryKey)), new(payload.RevisionId)),
        new(new(payload.SourceRepositoryKey), payload.SourceCommit, payload.Location is { } location ? ToDomain(location) : null), new(payload.Outcome),
        payload.RecordedAt, payload.ReproductionDate, payload.SuppliedAuthority, payload.Preconditions, payload.Scope);

    private static ObservationPayload FromDomain(VerificationObservation value) => new(
        value.Id.Value, value.ConcernContentRevisionId.Scope.RepositoryKey.Value, value.ConcernContentRevisionId.RevisionId.Value,
        value.SourcePin.RepositoryKey.Value, value.SourcePin.Commit, value.Outcome.Value,
        value.SourcePin.CodeReference is { } location ? FromDomain(location) : null,
        value.RecordedAt, value.ReproductionDate, value.SuppliedAuthority, value.Preconditions, value.Scope);
}
