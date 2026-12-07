using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace Epic.Designer.Contracts;

/// <summary>
/// Selects a supported provider endpoint in the workspace's organization.
/// </summary>
/// <remarks>
/// The member descriptions are what a model reads in the input and output schemas of the tools that carry this record.
/// </remarks>
public sealed record RegisterDesignerProvider(
    [property: Description("ID of the workspace, from designer_workspace_list.")] Guid WorkspaceId,
    [property: Description("The hosted Git provider: GitHub or AzureDevOps.")]
    [property: AllowedValues("GitHub", "AzureDevOps")] string Provider,
    [property: Description("Base URL of the provider, such as https://github.com or https://dev.azure.com/your-organization.")] Uri ServiceUrl);

/// <summary>
/// Exposes an endpoint without exposing its authentication material.
/// </summary>
public sealed record DesignerProvider(
    [property: Description("Provider connection ID. Pass it as providerConnectionId.")] Guid Id,
    [property: Description("GitHub or AzureDevOps.")] string Provider,
    [property: Description("Base URL of the provider.")] Uri ServiceUrl);

/// <summary>
/// Registers a hosted repository independently of any working checkout.
/// </summary>
public sealed record RegisterGitSource(
    [property: Description("ID of the workspace, from designer_workspace_list.")] Guid WorkspaceId,
    [property: Description("Provider connection ID, from designer_provider_list.")] Guid ProviderConnectionId,
    [property: Description("The provider's own address of the repository, such as owner/repository.")]
    string RepositoryLocator);

/// <summary>
/// Identifies the hosted source and the provider's stable repository key.
/// </summary>
public sealed record GitSourceDetail(
    [property: Description("Git source ID. Pass it as sourceId or gitRepositorySourceId.")] Guid Id,
    [property: Description("ID of the workspace that registered the source.")] Guid WorkspaceId,
    [property: Description("ID of the provider connection the source is read through.")] Guid ProviderConnectionId,
    [property: Description("GitHub or AzureDevOps.")] string Provider,
    [property: Description("Organization or owner of the repository at the provider.")] string ProviderOrganization,
    [property: Description("The provider's stable ID of the repository.")] string NativeRepositoryId,
    [property: Description("The repository as the provider names it.")] string RepositoryLocator,
    [property: Description("Display name of the repository.")] string RepositoryName);

/// <summary>
/// Reports the captured head and when it was observed.
/// </summary>
public sealed record GitBaselineDetail(
    [property: Description("Fully qualified branch, such as refs/heads/main.")] string RefName,
    [property: Description("Full commit ID of the branch head that was read.")] string ScannedHeadCommit,
    [property: Description("When the head was read, in UTC.")] DateTimeOffset ScannedAtUtc);

/// <summary>
/// Keeps the latest recorded inspection distinct from the provider's current head.
/// </summary>
public sealed record GitSourceInspection(
    [property: Description("The hosted source with its current provider labels.")] GitSourceDetail Source,
    [property: Description("The head of the latest recorded assessment on this branch; null when none was recorded.")] GitBaselineDetail? LatestRecordedScan,
    [property: Description("The branch head the provider reports now. Pass its scannedHeadCommit to designer_git_code_inspect and designer_implementation_update_record.")]
    GitBaselineDetail CurrentHead);

/// <summary>
/// Identifies the code selected by the reviewer. The server supplies the excerpt and path history.
/// </summary>
public sealed record CodeLocationInput(
    [property: Description("Path of the file in the repository, with forward slashes and no leading slash, such as src/Orders/Quote.cs.")] string RelativePath,
    [property: Description("First line of the range, from 1.")][property: Range(1, int.MaxValue)] int StartLine,
    [property: Description("Last line of the range, inclusive. At most 999 lines after startLine.")][property: Range(1, int.MaxValue)] int EndLine,
    [property: Description("Why this code is evidence for the assessment. Required when recording.")] string Explanation,
    [property: Description("Path of a text entry inside the file when the file is a ZIP package; omit for an ordinary file.")]
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ArchiveEntryPath = null);

/// <summary>
/// Retains exact text and the last change of the tracked file, including when the excerpt comes from an archive entry.
/// </summary>
public sealed record CodeLocationDetail(
    [property: Description("ID of the Git source the excerpt was read from.")] Guid GitRepositorySourceId,
    [property: Description("Path of the file in the repository.")] string RelativePath,
    [property: Description("First line of the range.")] int StartLine,
    [property: Description("Last line of the range, inclusive.")] int EndLine,
    [property: Description("The exact text of the lines at the inspected commit, with their own line endings.")] string Excerpt,
    [property: Description("Full ID of the last commit that changed the file at the inspected commit.")] string LastChangedCommit,
    [property: Description("Why the reviewer chose this code; empty in a preview.")] string Explanation,
    [property: Description("Path of the entry inside a ZIP package; null for an ordinary file.")] string? ArchiveEntryPath = null);

/// <summary>
/// Selects a path and line range before the reviewer has seen the code.
/// </summary>
public sealed record CodeRange(
    [property: Description("Path of the file in the repository, with forward slashes and no leading slash, such as src/Orders/Quote.cs.")] string RelativePath,
    [property: Description("First line of the range, from 1.")][property: Range(1, int.MaxValue)] int StartLine,
    [property: Description("Last line of the range, inclusive. At most 999 lines after startLine.")][property: Range(1, int.MaxValue)] int EndLine,
    [property: Description("Path of a text entry inside the file when the file is a ZIP package; omit for an ordinary file.")] string? ArchiveEntryPath = null);

/// <summary>
/// Reports the currently accessible sources and whether a provider could not be checked.
/// </summary>
public sealed record GitSourceCatalog(
    [property: Description("The registered sources the caller can read at the provider now.")] GitSourceDetail[] Sources,
    [property: Description("True when a provider could not be checked, so some sources may be missing.")] bool EvidenceUnavailable);

/// <summary>
/// Previews selected locations at the head the reviewer expects to inspect.
/// </summary>
public sealed record InspectGitCode(
    [property: Description("ID of the workspace, from designer_workspace_list.")] Guid WorkspaceId,
    [property: Description("Git source ID, from designer_git_source_list.")] Guid GitRepositorySourceId,
    [property: Description("Fully qualified branch, such as refs/heads/main.")] string RefName,
    [property: Description("Full commit ID of the branch head, the currentHead.scannedHeadCommit from designer_git_source_inspect. The call fails when the branch has moved.")]
    string ScannedHeadCommit,
    [property: Description("The line ranges to read, 1 to 50 distinct ranges. All excerpts together may hold at most 1 MiB of text.")] CodeRange[] Ranges);

/// <summary>
/// Returns verified locations together with the baseline that was inspected.
/// </summary>
public sealed record GitInspectionEvidence(
    [property: Description("Preview ID. Pass it as previewId to designer_implementation_update_record to record these excerpts without reading them again.")] Guid PreviewId,
    [property: Description("The hosted source with its current provider labels.")] GitSourceDetail Source,
    [property: Description("The branch head the excerpts were read at.")] GitBaselineDetail Baseline,
    [property: Description("The selected ranges with their exact text, in request order.")] CodeLocationDetail[] Locations);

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
public sealed record RecordImplementationUpdate(
    [property: Description("ID of the workspace, from designer_workspace_list.")] Guid WorkspaceId,
    [property: Description("ID of the active step, from designer_scenario_trace.")] Guid StepId,
    [property: Description("ID of a requirement linked to the step, from designer_scenario_trace.")] string RequirementId,
    [property: Description("Git source ID, from designer_git_source_list.")] Guid GitRepositorySourceId,
    [property: Description("Fully qualified branch, such as refs/heads/main.")] string RefName,
    [property: Description("Full commit ID of the inspected branch head, from designer_git_source_inspect. The call fails when the branch has moved.")]
    string ScannedHeadCommit,
    [property: Description("The requirement's descriptionVersion as read; the call fails when the wording changed since.")] string ExpectedRequirementVersion,
    [property: Description("The step's descriptionVersion as read; the call fails when the wording changed since.")] string ExpectedStepVersion,
    [property: Description("ID of the latest assessment for this step, requirement, source and branch, from designer_scenario_trace or designer_implementation_history; null when there is none.")]
    Guid? ExpectedLatestUpdateId,
    [property: Description("A new UUID chosen by the caller for this assessment. Reuse it with the same payload to retry safely.")] Guid UpdateId,
    [property: Description("Implemented and Partial need at least one location; NoImplementationFound needs none. Partial also needs gaps.")]
    [property: JsonRequired] ImplementationAssessment Assessment,
    [property: Description("What was found, in plain words. Required.")] string Summary,
    [property: Description("What is still missing. Required for Partial; null otherwise.")] string? Gaps,
    [property: Description("The code that supports the assessment, at most 50 distinct ranges, each with an explanation.")] CodeLocationInput[] Locations,
    [property: Description("Preview ID from designer_git_code_inspect for the same ranges, to record the excerpts already read; omit to read them now.")]
    Guid? PreviewId = null);

/// <summary>
/// Returns a retained assessment and flags earlier wording against the current model.
/// </summary>
public sealed record ImplementationUpdateSummary(
    [property: Description("Implementation update ID. Pass it as updateId to designer_implementation_update_read.")] Guid Id,
    [property: Description("ID of the assessed step.")] Guid StepId,
    [property: Description("ID of the assessed requirement.")] string RequirementId,
    [property: Description("The Git source that was inspected.")] GitSourceDetail Source,
    [property: Description("The branch head that was inspected.")] GitBaselineDetail Baseline,
    [property: Description("Implemented, Partial or NoImplementationFound.")] ImplementationAssessment Assessment,
    [property: Description("What was found, as recorded.")] string Summary,
    [property: Description("What was still missing, as recorded; null when none was.")] string? Gaps,
    [property: Description("When the assessment was recorded, in UTC.")] DateTimeOffset RecordedAtUtc,
    [property: Description("Who recorded the assessment.")] string RecordedBy,
    [property: Description("Order of the assessment for its step, requirement, source and branch, from 1.")] int Sequence,
    [property: Description("True when the requirement wording has changed since the assessment.")] bool EarlierRequirementWording,
    [property: Description("True when the step wording has changed since the assessment.")] bool EarlierStepWording);

/// <summary>
/// Includes the reviewed descriptions and code excerpts for a specific update.
/// </summary>
public sealed record ImplementationUpdateDetail(
    [property: Description("The assessment.")] ImplementationUpdateSummary Update,
    [property: Description("The requirement wording the assessment was made against.")] string ReviewedRequirementDescription,
    [property: Description("The step wording the assessment was made against.")] string ReviewedStepDescription,
    [property: Description("The recorded code excerpts, in recorded order.")] CodeLocationDetail[] Locations);

/// <summary>
/// Returns a page of assessments for one step requirement, source and ref.
/// </summary>
public sealed record ImplementationHistory(
    [property: Description("Up to 25 assessments, newest first.")] ImplementationUpdateSummary[] Updates,
    [property: Description("Pass as beforeSequence to read the next older page; null when there is none.")] int? NextBeforeSequence);
