using System.Security.Cryptography;
using System.Text.Json;
using Epic.Designer.Contracts;

namespace Epic.Designer;

/// <summary>
/// Computes the persisted fingerprint of the exact scenario creation request.
/// </summary>
/// <remarks>
/// Version 1 preserves the original fingerprint bytes. The field names, order and null handling below
/// belong to the persisted format. If a new input changes the write, add a new fingerprint version and
/// keep this projection for version 1 replays.
/// </remarks>
internal static class ScenarioCreationFingerprint
{
    /// <summary>
    /// Hashes the version 1 request projection.
    /// </summary>
    internal static string Of(ScenarioCreationPlan plan)
    {
        byte[] versionOne = JsonSerializer.SerializeToUtf8Bytes(new
        {
            WorkspaceId = plan.WorkspaceId,
            DomainId = plan.DomainId,
            Id = plan.Id,
            Title = plan.Title,
            Narrative = ProjectNarrative(plan.Narrative),
            RootFlow = ProjectRootFlow(plan.RootFlow),
            RequirementLinks = plan.RequirementLinks?.Select(link => link is null ? null : new
            {
                RequirementId = link.RequirementId,
                StepReference = link.StepReference,
                ExpectedDescriptionVersion = link.ExpectedDescriptionVersion
            })
        });
        return Convert.ToHexString(SHA256.HashData(versionOne));
    }

    private static object? ProjectNarrative(ScenarioNarrative? narrative) => narrative is null ? null : new
    {
        BusinessPurpose = narrative.BusinessPurpose,
        StartingFacts = narrative.StartingFacts is { } facts ? new
        {
            Preconditions = facts.Preconditions,
            Assumptions = facts.Assumptions
        } : null,
        Interaction = narrative.Interaction is { } interaction ? new
        {
            Participant = interaction.Participant,
            Trigger = interaction.Trigger,
            InformationUsed = interaction.InformationUsed,
            Actions = interaction.Actions
        } : null,
        SuccessfulOutcome = narrative.SuccessfulOutcome,
        AlternativeOutcomes = narrative.AlternativeOutcomes?.Select(outcome => outcome is null ? null : new
        {
            Title = outcome.Title,
            Outcome = outcome.Outcome,
            Unresolved = outcome.Unresolved
        }),
        OpenQuestions = narrative.OpenQuestions?.Select(question => question is null ? null : new
        {
            Question = question.Question,
            Blocks = question.Blocks
        }),
        SourceSections = narrative.SourceSections,
        Placement = narrative.Placement is { } placement ? new
        {
            Section = placement.Section,
            Group = placement.Group,
            SectionOrder = placement.SectionOrder,
            Position = placement.Position,
            IsGroupOverview = placement.IsGroupOverview
        } : null,
        ProcessDiagram = narrative.ProcessDiagram
    };

    private static object? ProjectRootFlow(ScenarioRootFlowInput? root) => root is null ? null : new
    {
        Reference = root.Reference,
        Name = root.Name,
        Steps = ProjectSteps(root.Steps),
        Subprocesses = root.Subprocesses?.Select(flow => flow is null ? null : new
        {
            Reference = flow.Reference,
            ParentReference = flow.ParentReference,
            Name = flow.Name,
            Position = flow.Position,
            Steps = ProjectSteps(flow.Steps)
        })
    };

    private static object? ProjectSteps(ScenarioStepInput[]? steps) => steps?.Select(step => step is null ? null : new
    {
        Reference = step.Reference,
        Label = step.Label,
        Description = step.Description,
        Position = step.Position
    });
}
