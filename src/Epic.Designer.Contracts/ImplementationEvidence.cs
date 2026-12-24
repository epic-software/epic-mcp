using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace Epic.Designer.Contracts;

/// <summary>
/// Selects a supported provider endpoint in the workspace's organization.
/// </summary>
/// <param name="WorkspaceId">ID of the workspace.</param>
/// <param name="Provider">The hosted Git provider: GitHub or AzureDevOps.</param>
/// <param name="ServiceUrl">Base URL of the provider, such as https://github.com or https://dev.azure.com/your-organization.</param>
public sealed record RegisterDesignerProvider(
    Guid WorkspaceId,
    [property: AllowedValues("GitHub", "AzureDevOps")] string Provider,
    Uri ServiceUrl);

/// <summary>
/// Exposes an endpoint without exposing its authentication material.
/// </summary>
/// <param name="Id">Provider connection ID.</param>
/// <param name="Provider">GitHub or AzureDevOps.</param>
/// <param name="ServiceUrl">Base URL of the provider.</param>
public sealed record DesignerProvider(Guid Id, string Provider, Uri ServiceUrl);

/// <summary>
/// Registers a hosted repository independently of any working checkout.
/// </summary>
/// <param name="WorkspaceId">ID of the workspace.</param>
/// <param name="ProviderConnectionId">Provider connection ID.</param>
/// <param name="RepositoryLocator">The provider's own address of the repository, such as owner/repository.</param>
public sealed record RegisterGitSource(Guid WorkspaceId, Guid ProviderConnectionId, string RepositoryLocator);

/// <summary>
/// Identifies the hosted source and the provider's stable repository key.
/// </summary>
/// <param name="Id">Git source ID.</param>
/// <param name="WorkspaceId">ID of the workspace that registered the source.</param>
/// <param name="ProviderConnectionId">ID of the provider connection the source is read through.</param>
/// <param name="Provider">GitHub or AzureDevOps.</param>
/// <param name="ProviderOrganization">Organization or owner of the repository at the provider.</param>
/// <param name="NativeRepositoryId">The provider's stable ID of the repository.</param>
/// <param name="RepositoryLocator">The repository as the provider names it.</param>
/// <param name="RepositoryName">Display name of the repository.</param>
/// <param name="ServiceUrl">Base URL of the provider, for a source that is read as it was recorded; null for one that is checked at the provider.</param>
/// <param name="RecordedAtUtc">When the source got these labels, in UTC, for a source that is read as it was recorded; null otherwise.</param>
/// <param name="RecordedBy">Who recorded these labels, for a source that is read as it was recorded; null otherwise.</param>
public sealed record GitSourceDetail(
    Guid Id,
    Guid WorkspaceId,
    Guid ProviderConnectionId,
    string Provider,
    string ProviderOrganization,
    string NativeRepositoryId,
    string RepositoryLocator,
    string RepositoryName,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Uri? ServiceUrl = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTimeOffset? RecordedAtUtc = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? RecordedBy = null);

/// <summary>
/// Reports the captured head and when it was observed.
/// </summary>
/// <param name="RefName">Fully qualified branch, such as refs/heads/main.</param>
/// <param name="ScannedHeadCommit">Full commit ID of the branch head that was read.</param>
/// <param name="ScannedAtUtc">When the head was read, in UTC.</param>
public sealed record GitBaselineDetail(string RefName, string ScannedHeadCommit, DateTimeOffset ScannedAtUtc);

/// <summary>
/// Keeps the latest recorded inspection distinct from the provider's current head.
/// </summary>
/// <param name="Source">The hosted source with its current provider labels.</param>
/// <param name="LatestRecordedScan">The head of the latest recorded assessment on this branch; null when none was recorded.</param>
/// <param name="CurrentHead">The branch head the provider reports now.</param>
public sealed record GitSourceInspection(
    GitSourceDetail Source,
    GitBaselineDetail? LatestRecordedScan,
    GitBaselineDetail CurrentHead);

/// <summary>
/// Identifies the code selected by the reviewer. The server supplies the excerpt and path history.
/// </summary>
/// <param name="RelativePath">Path of the file in the repository, with forward slashes and no leading slash, such as src/Orders/Quote.cs.</param>
/// <param name="StartLine">First line of the range, from 1.</param>
/// <param name="EndLine">Last line of the range, inclusive. At most 999 lines after startLine.</param>
/// <param name="Explanation">Why this code is evidence for the assessment. Required when recording.</param>
/// <param name="ArchiveEntryPath">Path of a text entry inside the file when the file is a ZIP package; omit for an ordinary file.</param>
public sealed record CodeLocationInput(
    string RelativePath,
    [property: Range(1, int.MaxValue)] int StartLine,
    [property: Range(1, int.MaxValue)] int EndLine,
    string Explanation,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ArchiveEntryPath = null);

/// <summary>
/// Retains exact text and the last change of the tracked file, including when the excerpt comes from an archive entry.
/// </summary>
/// <param name="GitRepositorySourceId">ID of the Git source the excerpt was read from.</param>
/// <param name="RelativePath">Path of the file in the repository.</param>
/// <param name="StartLine">First line of the range.</param>
/// <param name="EndLine">Last line of the range, inclusive.</param>
/// <param name="Excerpt">The exact text of the lines at the inspected commit, with their own line endings. Null when the text was left out on recording or removed later, which an empty text does not mean.</param>
/// <param name="LastChangedCommit">Full ID of the last commit that changed the file at the inspected commit.</param>
/// <param name="Explanation">Why the reviewer chose this code; empty in a preview.</param>
/// <param name="ArchiveEntryPath">Path of the entry inside a ZIP package; null for an ordinary file.</param>
public sealed record CodeLocationDetail(
    Guid GitRepositorySourceId,
    string RelativePath,
    int StartLine,
    int EndLine,
    string? Excerpt,
    string LastChangedCommit,
    string Explanation,
    string? ArchiveEntryPath = null);

/// <summary>
/// Selects a path and line range before the reviewer has seen the code.
/// </summary>
/// <param name="RelativePath">Path of the file in the repository, with forward slashes and no leading slash, such as src/Orders/Quote.cs.</param>
/// <param name="StartLine">First line of the range, from 1.</param>
/// <param name="EndLine">Last line of the range, inclusive. At most 999 lines after startLine.</param>
/// <param name="ArchiveEntryPath">Path of a text entry inside the file when the file is a ZIP package; omit for an ordinary file.</param>
public sealed record CodeRange(
    string RelativePath,
    [property: Range(1, int.MaxValue)] int StartLine,
    [property: Range(1, int.MaxValue)] int EndLine,
    string? ArchiveEntryPath = null);

/// <summary>
/// Reports the currently accessible sources and whether a provider could not be checked.
/// </summary>
/// <param name="Sources">The registered sources the caller can read at the provider now.</param>
/// <param name="EvidenceUnavailable">True when a provider could not be checked, so some sources may be missing.</param>
/// <param name="MoreSources">True when the storage has more sources than the list shows; null when the list is complete.</param>
public sealed record GitSourceCatalog(
    GitSourceDetail[] Sources,
    bool EvidenceUnavailable,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? MoreSources = null);

/// <summary>
/// Previews selected locations at the head the reviewer expects to inspect.
/// </summary>
/// <param name="WorkspaceId">ID of the workspace.</param>
/// <param name="GitRepositorySourceId">Git source ID.</param>
/// <param name="RefName">Fully qualified branch, such as refs/heads/main.</param>
/// <param name="ScannedHeadCommit">Full commit ID of the branch head. The call fails when the branch has moved.</param>
/// <param name="Ranges">The line ranges to read, 1 to 50 distinct ranges. All excerpts together may hold at most 1 MiB of text.</param>
public sealed record InspectGitCode(
    Guid WorkspaceId,
    Guid GitRepositorySourceId,
    string RefName,
    string ScannedHeadCommit,
    CodeRange[] Ranges);

/// <summary>
/// Returns verified locations together with the baseline that was inspected.
/// </summary>
/// <param name="PreviewId">Preview ID.</param>
/// <param name="Source">The hosted source with its current provider labels.</param>
/// <param name="Baseline">The branch head the excerpts were read at.</param>
/// <param name="Locations">The selected ranges with their exact text, in request order.</param>
public sealed record GitInspectionEvidence(
    Guid PreviewId,
    GitSourceDetail Source,
    GitBaselineDetail Baseline,
    CodeLocationDetail[] Locations);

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
/// <param name="WorkspaceId">ID of the workspace.</param>
/// <param name="StepId">ID of the active step.</param>
/// <param name="RequirementId">ID of a requirement linked to the step.</param>
/// <param name="GitRepositorySourceId">Git source ID.</param>
/// <param name="RefName">Fully qualified branch, such as refs/heads/main.</param>
/// <param name="ScannedHeadCommit">Full commit ID of the inspected branch head. The call fails when the branch has moved.</param>
/// <param name="ExpectedRequirementVersion">The requirement's descriptionVersion as read; the call fails when the wording changed since.</param>
/// <param name="ExpectedStepVersion">The step's descriptionVersion as read; the call fails when the wording changed since.</param>
/// <param name="ExpectedLatestUpdateId">ID of the latest assessment for this step, requirement, source and branch; null when there is none.</param>
/// <param name="UpdateId">A new UUID chosen by the caller for this assessment. Reuse it with the same payload to retry safely.</param>
/// <param name="Assessment">Implemented and Partial need at least one location; NoImplementationFound needs none. Partial also needs gaps.</param>
/// <param name="Summary">What was found, in plain words. Required.</param>
/// <param name="Gaps">What is still missing. Required for Partial; null otherwise.</param>
/// <param name="Locations">The code that supports the assessment, at most 50 distinct ranges, each with an explanation.</param>
/// <param name="PreviewId">Preview ID for the same ranges, to record the excerpts already read; omit to read them now.</param>
public sealed record RecordImplementationUpdate(
    Guid WorkspaceId,
    Guid StepId,
    string RequirementId,
    Guid GitRepositorySourceId,
    string RefName,
    string ScannedHeadCommit,
    string ExpectedRequirementVersion,
    string ExpectedStepVersion,
    Guid? ExpectedLatestUpdateId,
    Guid UpdateId,
    [property: JsonRequired] ImplementationAssessment Assessment,
    string Summary,
    string? Gaps,
    CodeLocationInput[] Locations,
    Guid? PreviewId = null);

/// <summary>
/// Returns a retained assessment and flags earlier wording against the current model.
/// </summary>
/// <param name="Id">Implementation update ID.</param>
/// <param name="StepId">ID of the assessed step.</param>
/// <param name="RequirementId">ID of the assessed requirement.</param>
/// <param name="Source">The Git source that was inspected.</param>
/// <param name="Baseline">The branch head that was inspected.</param>
/// <param name="Assessment">Implemented, Partial or NoImplementationFound.</param>
/// <param name="Summary">What was found, as recorded.</param>
/// <param name="Gaps">What was still missing, as recorded; null when none was.</param>
/// <param name="RecordedAtUtc">When the assessment was recorded, in UTC.</param>
/// <param name="RecordedBy">Who recorded the assessment.</param>
/// <param name="Sequence">Order of the assessment for its step, requirement, source and branch, from 1.</param>
/// <param name="EarlierRequirementWording">True when the requirement wording has changed since the assessment.</param>
/// <param name="EarlierStepWording">True when the step wording has changed since the assessment.</param>
public sealed record ImplementationUpdateSummary(
    Guid Id,
    Guid StepId,
    string RequirementId,
    GitSourceDetail Source,
    GitBaselineDetail Baseline,
    ImplementationAssessment Assessment,
    string Summary,
    string? Gaps,
    DateTimeOffset RecordedAtUtc,
    string RecordedBy,
    int Sequence,
    bool EarlierRequirementWording,
    bool EarlierStepWording);

/// <summary>
/// Includes the reviewed descriptions and code excerpts for a specific update.
/// </summary>
/// <param name="Update">The assessment.</param>
/// <param name="ReviewedRequirementDescription">The requirement wording the assessment was made against.</param>
/// <param name="ReviewedStepDescription">The step wording the assessment was made against.</param>
/// <param name="Locations">The recorded code excerpts, in recorded order.</param>
public sealed record ImplementationUpdateDetail(
    ImplementationUpdateSummary Update,
    string ReviewedRequirementDescription,
    string ReviewedStepDescription,
    CodeLocationDetail[] Locations);

/// <summary>
/// Returns a page of assessments for one step requirement, source and ref.
/// </summary>
/// <param name="Updates">Up to 25 assessments, newest first.</param>
/// <param name="NextBeforeSequence">Pass as beforeSequence to read the next older page; null when there is none.</param>
public sealed record ImplementationHistory(ImplementationUpdateSummary[] Updates, int? NextBeforeSequence);
