using Epic.Designer.Contracts;
using Epic.Designer.Domain;
using Authoring = Epic.Designer.Contracts.ScenarioNarrative;
using Narrative = Epic.Designer.Domain.ScenarioNarrative;

namespace Epic.Designer;

/// <summary>
/// Keeps Designer projections consistent across workflow boundaries.
/// </summary>
internal static class DesignerViews
{
    /// <summary>
    /// Maps a scenario and its full narrative to the scenario detail contract.
    /// </summary>
    internal static ScenarioDetail Map(Scenario value)
    {
        Narrative narrative = value.Narrative;
        var response = new Authoring(narrative.BusinessPurpose, new(narrative.Preconditions.ToArray(), narrative.Assumptions.ToArray()),
            new(narrative.Participant, narrative.Trigger, narrative.InformationUsed.ToArray(), narrative.Actions.ToArray()),
            narrative.SuccessfulOutcome.ToArray(),
            narrative.AlternativeOutcomes.Select(outcome => new ScenarioOutcome(outcome.Title, outcome.Outcome, outcome.Unresolved)).ToArray(),
            narrative.OpenQuestions.Select(question => new ScenarioQuestion(question.Question, question.Blocks)).ToArray(),
            narrative.SourceSections, value.Placement is { } placement
                ? new(placement.Section, placement.Group, placement.SectionOrder, placement.Position, placement.IsGroupOverview) : null, narrative.ProcessDiagram);
        return new(value.WorkspaceId, value.DomainId, value.Id, value.Title, response, value.ProcessFlowId, value.Version);
    }

    /// <summary>
    /// Maps a process flow to its detail contract with parent, position and structure version.
    /// </summary>
    internal static ProcessFlowDetail Map(ProcessFlow value) =>
        new(value.Id, value.Name, value.ParentFlowId, value.Position, value.StructureVersion);

    /// <summary>
    /// Maps a process step to its detail contract, adding the wording version of its description.
    /// </summary>
    internal static ProcessStepDetail Map(ProcessStep value) =>
        new(value.Id, value.ProcessFlowId, value.Label, value.Description, value.Position, value.RetiredAtUtc,
            Requirement.VersionOf(value.Description));

    /// <summary>
    /// Maps a requirement to its detail contract, adding the wording version of its description.
    /// </summary>
    internal static RequirementDetail Map(Requirement value) =>
        new(value.Id, value.Description, Requirement.VersionOf(value.Description));

    /// <summary>
    /// Maps a Git repository source to its detail contract with provider and repository identity.
    /// </summary>
    internal static GitSourceDetail Map(GitRepositorySource value) => new(value.Id, value.WorkspaceId, value.ProviderConnectionId, value.Provider,
        value.ProviderOrganization, value.NativeRepositoryId, value.RepositoryLocator, value.RepositoryName,
        value.ServiceUrl is { } service ? new Uri(service) : null, value.RecordedAtUtc, value.RecordedBy);

    /// <summary>
    /// Maps an inspection baseline to its ref, scanned head commit and scan time.
    /// </summary>
    internal static GitBaselineDetail Map(GitSourceBaseline value) => new(value.RefName, value.ScannedHeadCommit, value.ScannedAtUtc);

    /// <summary>
    /// Summarizes an implementation update with its source and baseline, flagging requirement
    /// or step wording that differs from the wording the update reviewed. A source that is shown as it was recorded
    /// has the labels that the assessment retained, so a later registration does not change what an assessment says.
    /// </summary>
    internal static ImplementationUpdateSummary Summarize(AssessmentRecord value, GitRepositorySource source,
        Requirement requirement, ProcessStep step) =>
        new(value.Id, value.StepId, value.RequirementId, Map(source.ServiceUrl is null ? source : AsRetained(value, source)), Map(value.Baseline), value.Assessment switch
        {
            Assessment.Implemented => ImplementationAssessment.Implemented,
            Assessment.Partial => ImplementationAssessment.Partial,
            Assessment.NoImplementationFound => ImplementationAssessment.NoImplementationFound,
            _ => throw new InvalidOperationException("The stored assessment is unrecognized.")
        },
            value.Summary, value.Gaps, value.RecordedAtUtc, value.RecordedBy, value.Sequence,
            value.ReviewedRequirementDescription != requirement.Description, value.ReviewedStepDescription != step.Description);

    private static GitRepositorySource AsRetained(AssessmentRecord value, GitRepositorySource source) => source with
    {
        ProviderOrganization = value.SourceLabels.Organization,
        RepositoryLocator = value.SourceLabels.Locator,
        RepositoryName = value.SourceLabels.RepositoryName,
        RecordedAtUtc = value.RecordedAtUtc,
        RecordedBy = value.RecordedBy
    };
}
