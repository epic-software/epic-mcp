using Epic.Designer.Contracts;
using Epic.Mcp;

namespace Epic.Modules.Designer.SchemaText;

/// <summary>
/// Holds what a model reads for the members of the records in <c>Epic.Designer.Contracts/ImplementationEvidence.cs</c>.
/// </summary>
internal static class ImplementationEvidenceSchemaText
{
    /// <summary>
    /// Gets the text per member.
    /// </summary>
    internal static SchemaDescriptions Descriptions { get; } = new()
    {
        { (RegisterDesignerProvider value) => value.WorkspaceId, "ID of the workspace, from designer_workspace_list." },
        { (RegisterDesignerProvider value) => value.Provider, "The hosted Git provider: GitHub or AzureDevOps." },
        { (RegisterDesignerProvider value) => value.ServiceUrl, "Base URL of the provider, such as https://github.com or https://dev.azure.com/your-organization." },

        { (DesignerProvider value) => value.Id, "Provider connection ID. Pass it as providerConnectionId." },
        { (DesignerProvider value) => value.Provider, "GitHub or AzureDevOps." },
        { (DesignerProvider value) => value.ServiceUrl, "Base URL of the provider." },

        { (RegisterGitSource value) => value.WorkspaceId, "ID of the workspace, from designer_workspace_list." },
        { (RegisterGitSource value) => value.ProviderConnectionId, "Provider connection ID, from designer_provider_list." },
        { (RegisterGitSource value) => value.RepositoryLocator, "The provider's own address of the repository, such as owner/repository." },

        { (GitSourceDetail value) => value.Id, "Git source ID. Pass it as sourceId or gitRepositorySourceId." },
        { (GitSourceDetail value) => value.WorkspaceId, "ID of the workspace that registered the source." },
        { (GitSourceDetail value) => value.ProviderConnectionId, "ID of the provider connection the source is read through." },
        { (GitSourceDetail value) => value.Provider, "GitHub or AzureDevOps." },
        { (GitSourceDetail value) => value.ProviderOrganization, "Organization or owner of the repository at the provider." },
        { (GitSourceDetail value) => value.NativeRepositoryId, "The provider's stable ID of the repository." },
        { (GitSourceDetail value) => value.RepositoryLocator, "The repository as the provider names it." },
        { (GitSourceDetail value) => value.RepositoryName, "Display name of the repository." },
        { (GitSourceDetail value) => value.ServiceUrl, "Base URL of the provider. Only on a source that is shown as it was recorded." },
        { (GitSourceDetail value) => value.RecordedAtUtc, "When the source got these labels, in UTC. Only on a source that is shown as it was recorded." },
        { (GitSourceDetail value) => value.RecordedBy, "Who reported these labels. Only on a source that is shown as it was recorded; the host checked no provider." },

        { (GitBaselineDetail value) => value.RefName, "Fully qualified branch, such as refs/heads/main." },
        { (GitBaselineDetail value) => value.ScannedHeadCommit, "Full commit ID of the branch head that was read." },
        { (GitBaselineDetail value) => value.ScannedAtUtc, "When the head was read, in UTC." },

        { (GitSourceInspection value) => value.Source, "The hosted source with its current provider labels." },
        { (GitSourceInspection value) => value.LatestRecordedScan, "The head of the latest recorded assessment on this branch; null when none was recorded." },
        { (GitSourceInspection value) => value.CurrentHead, "The branch head the provider reports now. Pass its scannedHeadCommit to designer_git_code_inspect and designer_implementation_update_record." },

        { (CodeLocationInput value) => value.RelativePath, "Path of the file in the repository, with forward slashes and no leading slash, such as src/Orders/Quote.cs." },
        { (CodeLocationInput value) => value.StartLine, "First line of the range, from 1." },
        { (CodeLocationInput value) => value.EndLine, "Last line of the range, inclusive. At most 999 lines after startLine." },
        { (CodeLocationInput value) => value.Explanation, "Why this code is evidence for the assessment. Required when recording." },
        { (CodeLocationInput value) => value.ArchiveEntryPath, "Path of a text entry inside the file when the file is a ZIP package; omit for an ordinary file." },

        { (CodeLocationDetail value) => value.GitRepositorySourceId, "ID of the Git source the excerpt was read from." },
        { (CodeLocationDetail value) => value.RelativePath, "Path of the file in the repository." },
        { (CodeLocationDetail value) => value.StartLine, "First line of the range." },
        { (CodeLocationDetail value) => value.EndLine, "Last line of the range, inclusive." },
        { (CodeLocationDetail value) => value.Excerpt, "The exact text of the lines at the inspected commit, with their own line endings; null when the text was left out on recording or removed later. Empty text means that the lines are empty." },
        { (CodeLocationDetail value) => value.LastChangedCommit, "Full ID of the last commit that changed the file at the inspected commit." },
        { (CodeLocationDetail value) => value.Explanation, "Why the reviewer chose this code; empty in a preview." },
        { (CodeLocationDetail value) => value.ArchiveEntryPath, "Path of the entry inside a ZIP package; null for an ordinary file." },

        { (CodeRange value) => value.RelativePath, "Path of the file in the repository, with forward slashes and no leading slash, such as src/Orders/Quote.cs." },
        { (CodeRange value) => value.StartLine, "First line of the range, from 1." },
        { (CodeRange value) => value.EndLine, "Last line of the range, inclusive. At most 999 lines after startLine." },
        { (CodeRange value) => value.ArchiveEntryPath, "Path of a text entry inside the file when the file is a ZIP package; omit for an ordinary file." },

        { (GitSourceCatalog value) => value.Sources, "The registered sources the caller can read at the provider now." },
        { (GitSourceCatalog value) => value.MoreSources, "True when the host has more sources than the 1,000 in this list; absent when the list is complete." },
        { (GitSourceCatalog value) => value.EvidenceUnavailable, "True when a provider could not be checked, so some sources may be missing." },

        { (InspectGitCode value) => value.WorkspaceId, "ID of the workspace, from designer_workspace_list." },
        { (InspectGitCode value) => value.GitRepositorySourceId, "Git source ID, from designer_git_source_list." },
        { (InspectGitCode value) => value.RefName, "Fully qualified branch, such as refs/heads/main." },
        { (InspectGitCode value) => value.ScannedHeadCommit, "Full commit ID of the branch head, the currentHead.scannedHeadCommit from designer_git_source_inspect. The call fails when the branch has moved." },
        { (InspectGitCode value) => value.Ranges, "The line ranges to read, 1 to 50 distinct ranges. All excerpts together may hold at most 1 MiB of text." },

        { (RecordImplementationUpdate value) => value.WorkspaceId, "ID of the workspace, from designer_workspace_list." },
        { (RecordImplementationUpdate value) => value.StepId, "ID of the active step, from designer_scenario_trace." },
        { (RecordImplementationUpdate value) => value.RequirementId, "ID of a requirement linked to the step, from designer_scenario_trace." },
        { (RecordImplementationUpdate value) => value.GitRepositorySourceId, "Git source ID, from designer_git_source_list." },
        { (RecordImplementationUpdate value) => value.RefName, "Fully qualified branch, such as refs/heads/main." },
        { (RecordImplementationUpdate value) => value.ScannedHeadCommit, "Full commit ID of the inspected branch head, from designer_git_source_inspect. The call fails when the branch has moved." },
        { (RecordImplementationUpdate value) => value.ExpectedRequirementVersion, "The requirement's descriptionVersion as read; the call fails when the wording changed since." },
        { (RecordImplementationUpdate value) => value.ExpectedStepVersion, "The step's descriptionVersion as read; the call fails when the wording changed since." },
        { (RecordImplementationUpdate value) => value.ExpectedLatestUpdateId, "ID of the latest assessment for this step, requirement, source and branch, from designer_scenario_trace or designer_implementation_history; null when there is none." },
        { (RecordImplementationUpdate value) => value.UpdateId, "A new UUID chosen by the caller for this assessment. Reuse it with the same payload to retry safely." },
        { (RecordImplementationUpdate value) => value.Assessment, "Implemented and Partial need at least one location; NoImplementationFound needs none. Partial also needs gaps." },
        { (RecordImplementationUpdate value) => value.Summary, "What was found, in plain words. Required." },
        { (RecordImplementationUpdate value) => value.Gaps, "What is still missing. Required for Partial; null otherwise." },
        { (RecordImplementationUpdate value) => value.Locations, "The code that supports the assessment, at most 50 distinct ranges, each with an explanation." },
        { (RecordImplementationUpdate value) => value.PreviewId, "Preview ID from designer_git_code_inspect for the same ranges, to record the excerpts already read; omit to read them now." },

        { (ImplementationUpdateSummary value) => value.Id, "Implementation update ID. Pass it as updateId to designer_implementation_update_read." },
        { (ImplementationUpdateSummary value) => value.StepId, "ID of the assessed step." },
        { (ImplementationUpdateSummary value) => value.RequirementId, "ID of the assessed requirement." },
        { (ImplementationUpdateSummary value) => value.Source, "The Git source that was inspected." },
        { (ImplementationUpdateSummary value) => value.Baseline, "The branch head that was inspected." },
        { (ImplementationUpdateSummary value) => value.Assessment, "Implemented, Partial or NoImplementationFound." },
        { (ImplementationUpdateSummary value) => value.Summary, "What was found, as recorded." },
        { (ImplementationUpdateSummary value) => value.Gaps, "What was still missing, as recorded; null when none was." },
        { (ImplementationUpdateSummary value) => value.RecordedAtUtc, "When the assessment was recorded, in UTC." },
        { (ImplementationUpdateSummary value) => value.RecordedBy, "Who recorded the assessment." },
        { (ImplementationUpdateSummary value) => value.Sequence, "Order of the assessment for its step, requirement, source and branch, from 1." },
        { (ImplementationUpdateSummary value) => value.EarlierRequirementWording, "True when the requirement wording has changed since the assessment." },
        { (ImplementationUpdateSummary value) => value.EarlierStepWording, "True when the step wording has changed since the assessment." },

        { (ImplementationHistory value) => value.Updates, "Up to 25 assessments, newest first." },
        { (ImplementationHistory value) => value.NextBeforeSequence, "Pass as beforeSequence to read the next older page; null when there is none." }
    };
}
