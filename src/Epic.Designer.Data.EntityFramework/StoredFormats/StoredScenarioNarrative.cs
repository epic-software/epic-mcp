using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using Epic.Designer.Domain;

namespace Epic.Designer.Data.EntityFramework.StoredFormats;

/// <summary>
/// Reads and writes the frozen stored form of a scenario narrative.
/// </summary>
/// <remarks>
/// Every stored name stands next to the member that holds its value, so renaming a member of the domain
/// narrative is a compile error here and the stored name stays the same. The names and their order are
/// the ones earlier builds produced by serializing the domain record. A list or an optional member that a
/// retained row lacks reads as empty or absent, so a new member must be optional. Changing a stored name
/// needs a migration of the retained rows and an update of the stored-format test vector.
/// <para>
/// The placement of a scenario is not part of this document. Earlier builds stored it here as the member
/// <c>Placement</c>; the migration <c>AddScenarioPlacementAndRelationshipVersion</c> moved it to the placement columns
/// of the scenario row and removed the member. A document that still has it reads without it.
/// </para>
/// </remarks>
internal static class StoredScenarioNarrative
{
    /// <summary>
    /// Writes a narrative as its stored JSON document.
    /// </summary>
    /// <param name="narrative">The admitted narrative.</param>
    /// <returns>The JSON text of the stored document.</returns>
    internal static string Write(ScenarioNarrative narrative) => JsonSerializer.Serialize(new Document
    {
        BusinessPurpose = narrative.BusinessPurpose,
        Preconditions = Items(narrative.Preconditions),
        Assumptions = Items(narrative.Assumptions),
        Participant = narrative.Participant,
        Trigger = narrative.Trigger,
        InformationUsed = Items(narrative.InformationUsed),
        Actions = Items(narrative.Actions),
        SuccessfulOutcome = Items(narrative.SuccessfulOutcome),
        AlternativeOutcomes = narrative.AlternativeOutcomes.IsDefault ? [] : narrative.AlternativeOutcomes
            .Select(outcome => new Alternative { Title = outcome.Title, Outcome = outcome.Outcome, Unresolved = outcome.Unresolved })
            .ToArray(),
        OpenQuestions = narrative.OpenQuestions.IsDefault ? [] : narrative.OpenQuestions
            .Select(question => new Question { Text = question.Question, Blocks = question.Blocks }).ToArray(),
        SourceSections = narrative.SourceSections,
        ProcessDiagram = narrative.ProcessDiagram
    });

    /// <summary>
    /// Reads a stored document back into a narrative.
    /// </summary>
    /// <param name="stored">The JSON text of a stored document.</param>
    /// <returns>The narrative, with every list present.</returns>
    /// <exception cref="JsonException">The text is not a JSON object of this document.</exception>
    internal static ScenarioNarrative Read(string stored)
    {
        Document document = JsonSerializer.Deserialize<Document>(stored) ?? throw new JsonException("Scenario narrative is missing.");
        return new(document.BusinessPurpose ?? "", Items(document.Preconditions), Items(document.Assumptions),
            document.Participant ?? "", document.Trigger ?? "", Items(document.InformationUsed), Items(document.Actions),
            Items(document.SuccessfulOutcome),
            [.. (document.AlternativeOutcomes ?? []).Select(outcome =>
                new ScenarioAlternative(outcome.Title ?? "", outcome.Outcome ?? "", outcome.Unresolved))],
            [.. (document.OpenQuestions ?? []).Select(question => new ScenarioOpenQuestion(question.Text ?? "", question.Blocks ?? ""))],
            document.SourceSections ?? "", document.ProcessDiagram);
    }

    private static string[] Items(ImmutableArray<string> values) => values.IsDefault ? [] : [.. values];

    private static ImmutableArray<string> Items(string[]? values) => [.. values ?? []];

    private sealed class Document
    {
        [JsonPropertyName("BusinessPurpose"), JsonPropertyOrder(0)]
        public string? BusinessPurpose { get; init; }

        [JsonPropertyName("Preconditions"), JsonPropertyOrder(1)]
        public string[]? Preconditions { get; init; }

        [JsonPropertyName("Assumptions"), JsonPropertyOrder(2)]
        public string[]? Assumptions { get; init; }

        [JsonPropertyName("Participant"), JsonPropertyOrder(3)]
        public string? Participant { get; init; }

        [JsonPropertyName("Trigger"), JsonPropertyOrder(4)]
        public string? Trigger { get; init; }

        [JsonPropertyName("InformationUsed"), JsonPropertyOrder(5)]
        public string[]? InformationUsed { get; init; }

        [JsonPropertyName("Actions"), JsonPropertyOrder(6)]
        public string[]? Actions { get; init; }

        [JsonPropertyName("SuccessfulOutcome"), JsonPropertyOrder(7)]
        public string[]? SuccessfulOutcome { get; init; }

        [JsonPropertyName("AlternativeOutcomes"), JsonPropertyOrder(8)]
        public Alternative[]? AlternativeOutcomes { get; init; }

        [JsonPropertyName("OpenQuestions"), JsonPropertyOrder(9)]
        public Question[]? OpenQuestions { get; init; }

        [JsonPropertyName("SourceSections"), JsonPropertyOrder(10)]
        public string? SourceSections { get; init; }

        [JsonPropertyName("ProcessDiagram"), JsonPropertyOrder(12)]
        public string? ProcessDiagram { get; init; }
    }

    private sealed class Alternative
    {
        [JsonPropertyName("Title"), JsonPropertyOrder(0)]
        public string? Title { get; init; }

        [JsonPropertyName("Outcome"), JsonPropertyOrder(1)]
        public string? Outcome { get; init; }

        [JsonPropertyName("Unresolved"), JsonPropertyOrder(2)]
        public string? Unresolved { get; init; }
    }

    private sealed class Question
    {
        [JsonPropertyName("Question"), JsonPropertyOrder(0)]
        public string? Text { get; init; }

        [JsonPropertyName("Blocks"), JsonPropertyOrder(1)]
        public string? Blocks { get; init; }
    }
}
