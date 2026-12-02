using System.Collections.Immutable;
using Epic.Reviews.Domain;
using Epic.Reviews.Domain.Base;
using Epic.Reviews.Domain.Code;
using Epic.Reviews.Domain.Verification;

namespace Epic.Reviews;

/// <summary>
/// Projects a validated evidence revision onto the published review contract, once for Findings and Flags.
/// </summary>
/// <remarks>
/// Authored facts are copied as they are: null inventories stay null, order and supplied attribution are kept.
/// Display choices that were imported with the revision are added by <see cref="ImportedPresentationReader"/>
/// and never change the authored evidence.
/// </remarks>
public static class EvidenceRevisionMapper
{
    /// <summary>
    /// Maps one revision with its evidence and its imported presentation.
    /// </summary>
    /// <param name="revision">The already validated immutable evidence revision.</param>
    /// <returns>A transport snapshot of the revision.</returns>
    /// <exception cref="ArgumentNullException">The revision is null.</exception>
    /// <remarks>
    /// The start line of an excerpt is known only when its authored range follows the numeric convention of
    /// <see cref="LineRange.TryGetBounds"/>. Report bytes are copied only when a presentation block must be read
    /// from the report.
    /// </remarks>
    public static Contracts.EvidenceRevision Map(ConcernContentRevision revision)
    {
        ArgumentNullException.ThrowIfNull(revision);
        ConcernContent content = revision.Content;
        ImportedPresentation? imported = ImportedPresentationReader.Read(revision.BlockMetadata, revision.GetReportBytes, content.ClaimAssessment?.Text);
        var evidence = new Contracts.ReviewEvidence(
            Reporter: content.Reporter is { } reporter ? new(reporter.DisplayName, reporter.Initials, reporter.ExternalSubject) : null,
            ClaimAssessment: content.ClaimAssessment?.Text,
            CodeExcerpts: content.CodeExcerpts?.Select(excerpt => Excerpt(excerpt, imported)).ToImmutableArray(),
            ChainOfEvents: content.ChainOfEvents?.Steps.Select(step => new Contracts.ChainStep(step.Description, step.CodeExcerptId)).ToImmutableArray(),
            Reproduction: Reproduction(content.ReproductionReport),
            Citations: content.Citations?.Select(Citation).ToImmutableArray());
        var presentation = new Contracts.ReviewPresentation(imported?.PrimaryCodeExcerptId, imported?.ClaimRationale, imported?.Likelihood);
        return new Contracts.EvidenceRevision(
            Id: revision.Reference.RevisionId.Value,
            RepositoryKey: revision.Reference.Scope.RepositoryKey.Value,
            Title: content.Title,
            Description: content.ShortDescription,
            Severity: Severity(content.Severity),
            Evidence: evidence,
            Presentation: presentation);
    }

    /// <summary>
    /// Places a retained severity on the published display scale.
    /// </summary>
    /// <param name="severity">The retained severity.</param>
    /// <returns>The matching level, or Medium for a historical label outside the scale.</returns>
    /// <exception cref="ArgumentNullException">The severity is null.</exception>
    public static Contracts.ReviewSeverity Severity(Severity severity)
    {
        ArgumentNullException.ThrowIfNull(severity);
        return severity.Level switch
        {
            SeverityLevel.Critical => Contracts.ReviewSeverity.Critical,
            SeverityLevel.High => Contracts.ReviewSeverity.High,
            SeverityLevel.Low => Contracts.ReviewSeverity.Low,
            _ => Contracts.ReviewSeverity.Medium
        };
    }

    /// <summary>
    /// Places a stored severity label on the published display scale without loading its revision.
    /// </summary>
    /// <param name="label">The stored label. May be blank in a damaged row.</param>
    /// <returns>The matching level, or Medium for a blank label or a label outside the scale.</returns>
    public static Contracts.ReviewSeverity Severity(string? label) =>
        string.IsNullOrWhiteSpace(label) ? Contracts.ReviewSeverity.Medium : Severity(Domain.Severity.FromRetained(label));

    private static Contracts.CodeExcerpt Excerpt(CodeExcerpt excerpt, ImportedPresentation? imported)
    {
        CodeReference source = excerpt.CodeReference;
        int? startLine = source.Lines is { } lines && lines.TryGetBounds(out int first, out _) ? first : null;
        return new Contracts.CodeExcerpt(
            Id: excerpt.Id,
            RepositoryKey: source.RepositoryKey.Value,
            Path: source.Path,
            SourceLines: source.Lines?.Value,
            StartLine: startLine,
            Text: excerpt.Text,
            Commit: source.Commit,
            HighlightedRanges: ImportedPresentationReader.Highlights(imported, excerpt.Id));
    }

    private static Contracts.Citation Citation(Citation citation) => new(
        citation.Reference,
        citation.Description,
        citation.Captures?.Select(capture => new Contracts.Capture(capture.Passage, capture.SuppliedBy)).ToImmutableArray());

    private static Contracts.ReproductionEvidence? Reproduction(ReproductionReport? report) => report is null
        ? null
        : new(report.Plan,
            report.ExecutionRuns?.Select(run => new Contracts.ExecutionEvidence(Outcome(run.Outcome), run.SuppliedBy, run.Output)).ToImmutableArray(),
            report.Verification?.Select(Verification).ToImmutableArray());

    private static Contracts.ExecutionStatus Outcome(ExecutionOutcome outcome) => outcome switch
    {
        ExecutionOutcome.Reproduced => Contracts.ExecutionStatus.Reproduced,
        ExecutionOutcome.NotReproduced => Contracts.ExecutionStatus.NotReproduced,
        ExecutionOutcome.Inconclusive => Contracts.ExecutionStatus.Inconclusive,
        ExecutionOutcome.Blocked => Contracts.ExecutionStatus.Blocked,
        ExecutionOutcome.NotRun => Contracts.ExecutionStatus.NotRun,
        _ => throw new InvalidDataException("Stored execution outcome is invalid.")
    };

    private static Contracts.VerificationEvidence Verification(VerificationObservation observation) => new(
        Id: observation.Id.Value,
        RevisionRepositoryKey: observation.ConcernContentRevisionId.Scope.RepositoryKey.Value,
        RevisionId: observation.ConcernContentRevisionId.RevisionId.Value,
        SourceRepositoryKey: observation.SourcePin.RepositoryKey.Value,
        SourceCommit: observation.SourcePin.Commit,
        Outcome: observation.Outcome.Value,
        Location: observation.SourcePin.CodeReference is { } location
            ? new(location.RepositoryKey.Value, location.Commit, location.Path, location.Lines?.Value)
            : null,
        RecordedAt: observation.RecordedAt,
        ReproductionDate: observation.ReproductionDate,
        SuppliedAuthority: observation.SuppliedAuthority,
        Preconditions: observation.Preconditions,
        Scope: observation.Scope);
}
