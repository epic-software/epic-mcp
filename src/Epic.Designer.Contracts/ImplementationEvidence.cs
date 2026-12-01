using System.Text.Json.Serialization;

namespace Epic.Designer.Contracts;

/// <summary>
/// Selects a supported provider endpoint in the workspace's organization.
/// </summary>
public sealed record RegisterDesignerProvider(Guid WorkspaceId, string Provider, Uri ServiceUrl);

/// <summary>
/// Exposes an endpoint without exposing its authentication material.
/// </summary>
public sealed record DesignerProvider(Guid Id, string Provider, Uri ServiceUrl);

/// <summary>
/// Registers a hosted repository independently of any working checkout.
/// </summary>
public sealed record RegisterGitSource(Guid WorkspaceId, Guid ProviderConnectionId, string RepositoryLocator);

/// <summary>
/// Identifies the hosted source and the provider's stable repository key.
/// </summary>
public sealed record GitSourceDetail(Guid Id, Guid WorkspaceId, Guid ProviderConnectionId, string Provider,
    string ProviderOrganization, string NativeRepositoryId, string RepositoryLocator, string RepositoryName);

/// <summary>
/// Reports the captured head and when it was observed.
/// </summary>
public sealed record GitBaselineDetail(string RefName, string ScannedHeadCommit, DateTimeOffset ScannedAtUtc);

/// <summary>
/// Keeps the latest recorded inspection distinct from the provider's current head.
/// </summary>
public sealed record GitSourceInspection(GitSourceDetail Source, GitBaselineDetail? LatestRecordedScan, GitBaselineDetail CurrentHead);

/// <summary>
/// Identifies the code selected by the reviewer. The server supplies the excerpt and path history.
/// </summary>
public sealed record CodeLocationInput(string RelativePath, int StartLine, int EndLine, string Explanation,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ArchiveEntryPath = null);

/// <summary>
/// Retains exact text and the last change of the tracked file, including when the excerpt comes from an archive entry.
/// </summary>
public sealed record CodeLocationDetail(Guid GitRepositorySourceId, string RelativePath, int StartLine, int EndLine,
    string Excerpt, string LastChangedCommit, string Explanation, string? ArchiveEntryPath = null);

/// <summary>
/// Selects a path and line range before the reviewer has seen the code.
/// </summary>
public sealed record CodeRange(string RelativePath, int StartLine, int EndLine, string? ArchiveEntryPath = null);

/// <summary>
/// Reports the currently accessible sources and whether a provider could not be checked.
/// </summary>
public sealed record GitSourceCatalog(GitSourceDetail[] Sources, bool EvidenceUnavailable);

/// <summary>
/// Previews selected locations at the head the reviewer expects to inspect.
/// </summary>
public sealed record InspectGitCode(Guid WorkspaceId, Guid GitRepositorySourceId, string RefName,
    string ScannedHeadCommit, CodeRange[] Ranges);

/// <summary>
/// Returns verified locations together with the baseline that was inspected.
/// </summary>
public sealed record GitInspectionEvidence(Guid PreviewId, GitSourceDetail Source, GitBaselineDetail Baseline, CodeLocationDetail[] Locations);

/// <summary>
/// States how far one step implements the requirement in one inspected source.
/// </summary>
/// <remarks>
/// Travels as its name, like every other enum of a published contract, so a reader of a trace sees the
/// assessment and a reordered member cannot change the meaning of retained output.
/// </remarks>
[JsonConverter(typeof(JsonStringEnumConverter<ImplementationAssessment>))]
public enum ImplementationAssessment
{
    /// <summary>
    /// The reviewed portion is implemented.
    /// </summary>
    Implemented,

    /// <summary>
    /// Some behavior is present and a gap remains.
    /// </summary>
    Partial,

    /// <summary>
    /// Inspection found no implementation in the reviewed scope.
    /// </summary>
    NoImplementationFound
}

/// <summary>
/// Appends one immutable implementation assessment after validating both wording versions and the selected source.
/// </summary>
public sealed record RecordImplementationUpdate(Guid WorkspaceId, Guid StepId, string RequirementId, Guid GitRepositorySourceId,
    string RefName, string ScannedHeadCommit, string ExpectedRequirementVersion, string ExpectedStepVersion,
    Guid? ExpectedLatestUpdateId, Guid UpdateId, [property: JsonRequired] ImplementationAssessment Assessment, string Summary, string? Gaps,
    CodeLocationInput[] Locations, Guid? PreviewId = null);

/// <summary>
/// Returns a retained assessment and flags earlier wording against the current model.
/// </summary>
public sealed record ImplementationUpdateSummary(Guid Id, Guid StepId, string RequirementId, GitSourceDetail Source,
    GitBaselineDetail Baseline, ImplementationAssessment Assessment, string Summary, string? Gaps,
    DateTimeOffset RecordedAtUtc, string RecordedBy, int Sequence, bool EarlierRequirementWording, bool EarlierStepWording);

/// <summary>
/// Includes the reviewed descriptions and code excerpts for a specific update.
/// </summary>
public sealed record ImplementationUpdateDetail(ImplementationUpdateSummary Update, string ReviewedRequirementDescription,
    string ReviewedStepDescription, CodeLocationDetail[] Locations);

/// <summary>
/// Returns a page of assessments for one step requirement, source and ref.
/// </summary>
public sealed record ImplementationHistory(ImplementationUpdateSummary[] Updates, int? NextBeforeSequence);
