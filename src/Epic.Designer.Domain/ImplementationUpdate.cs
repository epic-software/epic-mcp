using System.Collections.Immutable;

namespace Epic.Designer.Domain;

/// <summary>
/// Identifies the hosted repository by the provider's stable key and routing locator.
/// </summary>
public sealed record GitRepositorySource(Guid Id, Guid WorkspaceId, Guid ProviderConnectionId, string Provider,
    string ProviderOrganization, string NativeRepositoryId, string RepositoryLocator, string RepositoryName)
{
    /// <summary>
    /// The base URL of the provider, kept where no provider connection stands behind the source; null otherwise.
    /// </summary>
    public string? ServiceUrl { get; init; }

    /// <summary>
    /// When the source got its labels, kept with <see cref="ServiceUrl"/>; null otherwise.
    /// </summary>
    public DateTimeOffset? RecordedAtUtc { get; init; }

    /// <summary>
    /// Who recorded the labels, kept with <see cref="ServiceUrl"/>; null otherwise.
    /// </summary>
    public string? RecordedBy { get; init; }
}

/// <summary>
/// Preserves the provider labels displayed on the original committed receipt.
/// </summary>
public sealed record GitSourceLabels(string Organization, string Locator, string RepositoryName);

/// <summary>
/// Pins the reference and commit that were actually inspected.
/// </summary>
public sealed record GitSourceBaseline(Guid GitRepositorySourceId, string RefName, string ScannedHeadCommit, DateTimeOffset ScannedAtUtc);

/// <summary>
/// Retains the exact selection and file provenance independently of later branch movement.
/// </summary>
/// <remarks>A null excerpt says that the text was left out on recording or removed later. An empty one is an empty selection.</remarks>
public sealed record CodeLocation(Guid GitRepositorySourceId, string RelativePath, int StartLine, int EndLine,
    string? Excerpt, string LastChangedCommit, string Explanation, string? ArchiveEntryPath = null);

/// <summary>
/// Describes the implementation observed within one source and step.
/// </summary>
public enum Assessment
{
    /// <summary>
    /// Source evidence covers the inspected behavior.
    /// </summary>
    Implemented,

    /// <summary>
    /// Some reviewed behavior is implemented and a known gap remains.
    /// </summary>
    Partial,

    /// <summary>
    /// A completed inspection found no implementation in its scope.
    /// </summary>
    NoImplementationFound
}

/// <summary>
/// Freezes one implementation assessment with its wording, baseline and attribution, without its code evidence.
/// </summary>
/// <remarks>
/// Lists and traces carry this record. The code evidence belongs to <see cref="ImplementationUpdate"/>, so a
/// reader cannot mistake an assessment that was read without its locations for one that has none.
/// </remarks>
public sealed record AssessmentRecord(Guid Id, Guid WorkspaceId, Guid StepId, string RequirementId,
    GitSourceBaseline Baseline, GitSourceLabels SourceLabels, string ReviewedRequirementDescription, string ReviewedStepDescription, Assessment Assessment,
    string Summary, string? Gaps, DateTimeOffset RecordedAtUtc, string RecordedBy, int Sequence, string Fingerprint);

/// <summary>
/// Completes one assessment with its ordered code locations as an append-only record.
/// </summary>
public sealed record ImplementationUpdate(AssessmentRecord Record, ImmutableArray<CodeLocation> Locations)
{
    /// <summary>
    /// Shares assessment admission between the request check and the captured evidence.
    /// </summary>
    public static bool MatchesEvidence(Assessment assessment, bool hasEvidence, string? gaps) =>
        Enum.IsDefined(assessment) && hasEvidence == (assessment != Assessment.NoImplementationFound)
        && (assessment != Assessment.Partial || !string.IsNullOrWhiteSpace(gaps));

    /// <summary>
    /// Checks that the assessment and the ordered evidence describe the same inspection.
    /// </summary>
    public void Validate()
    {
        if (Locations.IsDefault || !MatchesEvidence(Record.Assessment, !Locations.IsEmpty, Record.Gaps)
            || string.IsNullOrWhiteSpace(Record.Summary) || string.IsNullOrWhiteSpace(Record.RecordedBy))
        {
            throw new DefinitionRuleException("The assessment requires a summary, matching source evidence and any applicable gaps.");
        }

        var ranges = new HashSet<(string Path, string? Entry, int Start, int End)>();
        foreach (CodeLocation location in Locations)
        {
            if (location.GitRepositorySourceId != Record.Baseline.GitRepositorySourceId || location.StartLine < 1
                || location.EndLine < location.StartLine || string.IsNullOrWhiteSpace(location.Explanation)
                || !ranges.Add((location.RelativePath, location.ArchiveEntryPath, location.StartLine, location.EndLine)))
            {
                throw new DefinitionRuleException("Code locations must belong to the inspected repository and have distinct valid ranges.");
            }
        }
    }
}
