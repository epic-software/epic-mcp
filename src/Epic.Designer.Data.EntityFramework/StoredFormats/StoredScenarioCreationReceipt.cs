using System.Text.Json;
using Epic.Designer.Contracts;

namespace Epic.Designer.Data.EntityFramework.StoredFormats;

/// <summary>
/// Reads and writes the frozen first version of a committed scenario creation receipt.
/// </summary>
/// <remarks>
/// The private records keep the names and structure of the original persisted receipt. Keep that layout
/// stable as the public result types change, so a replay still returns the state captured at commit.
/// </remarks>
internal static class StoredScenarioCreationReceipt
{
    private static readonly JsonSerializerOptions s_readOptions = new()
    {
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true
    };

    /// <summary>
    /// Stores the original result using the version 1 storage records.
    /// </summary>
    internal static string Write(ScenarioCreationReceipt receipt) => JsonSerializer.Serialize(new ReceiptV1(
        Store(receipt.Scenario), receipt.Flows.Select(Store).ToArray(), receipt.Steps.Select(Store).ToArray(),
        receipt.RequirementLinks.Select(link => new BindingV1(link.StepId,
            new(link.Requirement.Id, link.Requirement.Description, link.Requirement.DescriptionVersion))).ToArray()));

    /// <summary>
    /// Reconstructs the public result from the frozen storage records.
    /// </summary>
    internal static ScenarioCreationReceipt Read(string json)
    {
        ReceiptV1 receipt = JsonSerializer.Deserialize<ReceiptV1>(json, s_readOptions)
            ?? throw new JsonException("The saved scenario creation receipt is missing.");
        return new(Project(receipt.Scenario), receipt.Flows.Select(Project).ToArray(), receipt.Steps.Select(Project).ToArray(),
            receipt.RequirementLinks.Select(link => new StepRequirementLinkReceipt(link.StepId,
                new(link.Requirement.Id, link.Requirement.Description, link.Requirement.DescriptionVersion))).ToArray());
    }

    private static ScenarioV1 Store(ScenarioDetail scenario)
    {
        ScenarioNarrative narrative = scenario.Narrative;
        return new(scenario.WorkspaceId, scenario.DomainId, scenario.Id, scenario.Title,
            new(narrative.BusinessPurpose, new(narrative.StartingFacts.Preconditions, narrative.StartingFacts.Assumptions),
                new(narrative.Interaction.Participant, narrative.Interaction.Trigger, narrative.Interaction.InformationUsed, narrative.Interaction.Actions),
                narrative.SuccessfulOutcome, narrative.AlternativeOutcomes.Select(outcome => new OutcomeV1(outcome.Title, outcome.Outcome, outcome.Unresolved)).ToArray(),
                narrative.OpenQuestions.Select(question => new QuestionV1(question.Question, question.Blocks)).ToArray(),
                narrative.SourceSections, narrative.Placement is { } placement
                    ? new(placement.Section, placement.Group, placement.SectionOrder, placement.Position, placement.IsGroupOverview) : null,
                narrative.ProcessDiagram), scenario.ProcessFlowId, scenario.Version);
    }

    private static ScenarioDetail Project(ScenarioV1 scenario)
    {
        NarrativeV1 narrative = scenario.Narrative;
        return new(scenario.WorkspaceId, scenario.DomainId, scenario.Id, scenario.Title,
            new(narrative.BusinessPurpose, new(narrative.StartingFacts.Preconditions, narrative.StartingFacts.Assumptions),
                new(narrative.Interaction.Participant, narrative.Interaction.Trigger, narrative.Interaction.InformationUsed, narrative.Interaction.Actions),
                narrative.SuccessfulOutcome, narrative.AlternativeOutcomes.Select(outcome => new ScenarioOutcome(outcome.Title, outcome.Outcome, outcome.Unresolved)).ToArray(),
                narrative.OpenQuestions.Select(question => new ScenarioQuestion(question.Question, question.Blocks)).ToArray(),
                narrative.SourceSections, narrative.Placement is { } placement
                    ? new(placement.Section, placement.Group, placement.SectionOrder, placement.Position, placement.IsGroupOverview) : null,
                narrative.ProcessDiagram), scenario.ProcessFlowId, scenario.Version);
    }

    private static IdentityV1 Store(ScenarioCreationIdentity identity) => new(identity.Reference, identity.Id);

    private static ScenarioCreationIdentity Project(IdentityV1 identity) => new(identity.Reference, identity.Id);

    private sealed record ReceiptV1(ScenarioV1 Scenario, IdentityV1[] Flows, IdentityV1[] Steps, BindingV1[] RequirementLinks);

    private sealed record ScenarioV1(Guid WorkspaceId, string DomainId, string Id, string Title, NarrativeV1 Narrative, Guid? ProcessFlowId, long Version);

    private sealed record NarrativeV1(string BusinessPurpose, StartingFactsV1 StartingFacts, InteractionV1 Interaction,
        string[] SuccessfulOutcome, OutcomeV1[] AlternativeOutcomes, QuestionV1[] OpenQuestions, string SourceSections,
        PlacementV1? Placement, string? ProcessDiagram);

    private sealed record StartingFactsV1(string[] Preconditions, string[] Assumptions);

    private sealed record InteractionV1(string Participant, string Trigger, string[] InformationUsed, string[] Actions);

    private sealed record OutcomeV1(string Title, string Outcome, string? Unresolved);

    private sealed record QuestionV1(string Question, string Blocks);

    private sealed record PlacementV1(string Section, string? Group, int SectionOrder, int Position, bool IsGroupOverview);

    private sealed record IdentityV1(string Reference, Guid Id);

    private sealed record BindingV1(Guid StepId, RequirementV1 Requirement);

    private sealed record RequirementV1(string Id, string Description, string DescriptionVersion);
}
