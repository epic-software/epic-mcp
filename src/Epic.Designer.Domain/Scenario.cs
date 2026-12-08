using System.Collections.Immutable;

namespace Epic.Designer.Domain;

/// <summary>
/// Gives a published scenario a stable identity, a place in its context's catalogue and one optional entry
/// into the flow model.
/// </summary>
/// <remarks>
/// A scenario changes only through <see cref="Author"/>, <see cref="StartFlow"/>, <see cref="AssignFlow"/>
/// and <see cref="MoveTo"/>. Each of them checks the version the caller read and returns the next version.
/// The constructor restores a retained scenario without checking it. Rules that need the other scenarios
/// of a section are in <see cref="ScenarioSection"/>.
/// </remarks>
public sealed record Scenario(Guid WorkspaceId, string DomainId, string Id, string Title, ScenarioNarrative Narrative,
    ScenarioPlacement? Placement, Guid? ProcessFlowId, long Version)
{
    /// <summary>
    /// Maximum length of a new scenario's stable identity.
    /// </summary>
    public const int MaximumIdLength = 200;

    /// <summary>
    /// Maximum length of a scenario title.
    /// </summary>
    public const int MaximumTitleLength = 500;

    /// <summary>
    /// Creates a scenario, or revises the retained one while keeping its identity and its flow.
    /// </summary>
    /// <param name="previous">The retained scenario with this ID, or null when there is none.</param>
    /// <param name="workspaceId">The workspace of a new scenario. Ignored for a revision.</param>
    /// <param name="domainId">The domain of a new scenario. Ignored for a revision.</param>
    /// <param name="id">The ID of a new scenario. Ignored for a revision.</param>
    /// <param name="title">The authored title.</param>
    /// <param name="narrative">The admitted narrative.</param>
    /// <param name="placement">The admitted placement, or null for an unfiled scenario.</param>
    /// <param name="expectedVersion">The version the caller read, or null for a scenario the caller believes is new.</param>
    /// <returns>Version zero for a new scenario, otherwise the next version of the retained one.</returns>
    /// <exception cref="FlowConflictException">The expected version is not the retained version.</exception>
    /// <exception cref="DefinitionRuleException">The ID or the title is blank or too long.</exception>
    public static Scenario Author(Scenario? previous, Guid workspaceId, string domainId, string? id, string? title,
        ScenarioNarrative narrative, ScenarioPlacement? placement, long? expectedVersion)
    {
        RequireVersion(expectedVersion, previous?.Version);
        string admittedTitle = DefinitionRules.Text(title, "Scenario title", MaximumTitleLength, required: true);
        return previous is null
            ? new(workspaceId, domainId, DefinitionRules.Text(id, "Scenario ID", MaximumIdLength, required: true), admittedTitle, narrative, placement, null, 0)
            : previous with { Title = admittedTitle, Narrative = narrative, Placement = placement, Version = checked(previous.Version + 1) };
    }

    /// <summary>
    /// Gives a scenario without a flow a new root flow that carries its title.
    /// </summary>
    /// <param name="flowId">The ID of the flow to create. The caller checks that no flow has it yet.</param>
    /// <returns>The scenario with its flow reference, at the same version, and the root flow to store with it.</returns>
    /// <exception cref="DefinitionRuleException">The flow ID is empty.</exception>
    /// <exception cref="FlowConflictException">The scenario already has a flow.</exception>
    public (Scenario Scenario, ProcessFlow Root) StartFlow(Guid flowId)
    {
        if (flowId == Guid.Empty)
        {
            throw new DefinitionRuleException("New process flow ID is required.");
        }

        if (ProcessFlowId.HasValue)
        {
            throw new FlowConflictException("The scenario or the supplied process flow already exists with a flow assignment.");
        }

        return (this with { ProcessFlowId = flowId }, new ProcessFlow(WorkspaceId, DomainId, flowId, Title, null, null, 0));
    }

    /// <summary>
    /// Selects another root flow for the scenario, or clears the selection.
    /// </summary>
    /// <param name="flowId">The ID of the selected flow, or null to clear the selection.</param>
    /// <param name="selected">The retained flow with that ID in the scenario's workspace and domain, or null when there is none.</param>
    /// <param name="expectedVersion">The version the caller read.</param>
    /// <exception cref="FlowConflictException">The expected version is not the retained version.</exception>
    /// <exception cref="DefinitionRuleException">The selected flow is missing, has a parent or belongs elsewhere.</exception>
    public Scenario AssignFlow(Guid? flowId, ProcessFlow? selected, long expectedVersion)
    {
        RequireVersion(expectedVersion, Version);
        if (flowId.HasValue && (selected is not { ParentFlowId: null } || selected.Id != flowId
            || selected.WorkspaceId != WorkspaceId || selected.DomainId != DomainId))
        {
            throw new DefinitionRuleException("A scenario can reference only a root flow in the same workspace and domain.");
        }

        return this with { ProcessFlowId = flowId, Version = checked(Version + 1) };
    }

    /// <summary>
    /// Moves the scenario to a position and aligns its section order. An unfiled scenario becomes a member of the unnamed section.
    /// </summary>
    /// <returns>This instance when its placement is current, otherwise its next version.</returns>
    internal Scenario MoveTo(int position, int sectionOrder) => Placement is { } placed && placed.Position == position && placed.SectionOrder == sectionOrder
        ? this
        : this with
        {
            Placement = (Placement ?? ScenarioPlacement.Unfiled) with { Position = position, SectionOrder = sectionOrder },
            Version = checked(Version + 1)
        };

    internal static void RequireVersion(long? expected, long? retained)
    {
        if (expected != retained)
        {
            throw new FlowConflictException("The model changed. Reload it before editing.");
        }
    }
}

/// <summary>
/// Retains the placement of a scenario within its context's process catalogue.
/// </summary>
/// <remarks>
/// The section order belongs to the section: every scenario of a section carries the same value, and a
/// scenario of the unnamed section carries <see cref="UnfiledSectionOrder"/> so that it sorts last.
/// </remarks>
public sealed record ScenarioPlacement(string Section, string? Group, int SectionOrder, int Position, bool IsGroupOverview = false)
{
    /// <summary>
    /// The section order of the unnamed section, which sorts after every named section.
    /// </summary>
    public const int UnfiledSectionOrder = int.MaxValue;

    /// <summary>
    /// The placement a scenario without one gets when its section is ordered for the first time.
    /// </summary>
    public static ScenarioPlacement Unfiled { get; } = new("", null, UnfiledSectionOrder, 0);

    /// <summary>
    /// Admits an authored placement.
    /// </summary>
    /// <param name="section">The section title. Blank selects the unnamed section.</param>
    /// <param name="group">The group inside the section, or blank for none.</param>
    /// <param name="sectionOrder">The order of the section. Replaced by <see cref="UnfiledSectionOrder"/> in the unnamed section.</param>
    /// <param name="position">The position of the scenario in its section, from zero.</param>
    /// <param name="isGroupOverview">True when the scenario is the overview of its group.</param>
    /// <exception cref="DefinitionRuleException">
    /// A value is negative, a group is named without a section, or an overview has no group.
    /// </exception>
    public static ScenarioPlacement Admit(string? section, string? group, int sectionOrder, int position, bool isGroupOverview)
    {
        if (sectionOrder < 0 || position < 0)
        {
            throw new DefinitionRuleException("Scenario placement positions must be non-negative.");
        }

        string title = DefinitionRules.Text(section, "Scenario section", 200);
        string? member = string.IsNullOrWhiteSpace(group) ? null : DefinitionRules.Text(group, "Scenario group", 200);
        if (title.Length == 0 && member is not null)
        {
            throw new DefinitionRuleException("A scenario group belongs to a named section.");
        }

        if (isGroupOverview && member is null)
        {
            throw new DefinitionRuleException("An overview needs a scenario group.");
        }

        return new(title, member, title.Length == 0 ? UnfiledSectionOrder : sectionOrder, position, isGroupOverview);
    }
}

/// <summary>
/// Keeps the authored business narrative independent of the shared flow hierarchy.
/// </summary>
public sealed record ScenarioNarrative(string BusinessPurpose, ImmutableArray<string> Preconditions, ImmutableArray<string> Assumptions,
    string Participant, string Trigger, ImmutableArray<string> InformationUsed, ImmutableArray<string> Actions,
    ImmutableArray<string> SuccessfulOutcome, ImmutableArray<ScenarioAlternative> AlternativeOutcomes,
    ImmutableArray<ScenarioOpenQuestion> OpenQuestions, string SourceSections, string? ProcessDiagram = null)
{
    /// <summary>
    /// The largest number of entries in one list of a narrative.
    /// </summary>
    public const int MaximumEntries = 200;

    /// <summary>
    /// Admits an authored narrative: trims every text, requires the purpose, the participant, the trigger
    /// and every list entry, and bounds every text and list.
    /// </summary>
    /// <remarks>A null list is an empty list. A blank diagram is no diagram.</remarks>
    /// <exception cref="DefinitionRuleException">A required text is blank, a text is too long or a list has too many entries.</exception>
    public static ScenarioNarrative Admit(string? businessPurpose, IEnumerable<string?>? preconditions, IEnumerable<string?>? assumptions,
        string? participant, string? trigger, IEnumerable<string?>? informationUsed, IEnumerable<string?>? actions,
        IEnumerable<string?>? successfulOutcome, IEnumerable<ScenarioAlternative?>? alternativeOutcomes,
        IEnumerable<ScenarioOpenQuestion?>? openQuestions, string? sourceSections, string? processDiagram) =>
        new(DefinitionRules.Text(businessPurpose, "Business purpose", required: true), Entries(preconditions, "Precondition"),
            Entries(assumptions, "Assumption"), DefinitionRules.Text(participant, "Participant", required: true),
            DefinitionRules.Text(trigger, "Trigger", required: true), Entries(informationUsed, "Information used"),
            Entries(actions, "Action"), Entries(successfulOutcome, "Successful outcome"),
            [.. Bounded(alternativeOutcomes, "Alternative outcome").Select(outcome => new ScenarioAlternative(
                DefinitionRules.Text(outcome?.Title, "Alternative title", required: true),
                DefinitionRules.Text(outcome?.Outcome, "Alternative outcome", required: true),
                outcome?.Unresolved is null ? null : DefinitionRules.Text(outcome.Unresolved, "Unresolved decision")))],
            [.. Bounded(openQuestions, "Open question").Select(question => new ScenarioOpenQuestion(
                DefinitionRules.Text(question?.Question, "Open question", required: true),
                DefinitionRules.Text(question?.Blocks, "Blocked decision", required: true)))],
            DefinitionRules.Text(sourceSections, "Source sections"),
            string.IsNullOrWhiteSpace(processDiagram) ? null : DefinitionRules.Text(processDiagram, "Process diagram"));

    private static ImmutableArray<string> Entries(IEnumerable<string?>? values, string label) =>
        [.. Bounded(values, label).Select(value => DefinitionRules.Text(value, label, required: true))];

    private static T[] Bounded<T>(IEnumerable<T>? values, string label)
    {
        T[] entries = values?.ToArray() ?? [];
        return entries.Length <= MaximumEntries
            ? entries
            : throw new DefinitionRuleException($"{label} can have at most {MaximumEntries} entries.");
    }
}

/// <summary>
/// Records an alternative outcome without losing the outstanding decision.
/// </summary>
public sealed record ScenarioAlternative(string Title, string Outcome, string? Unresolved);

/// <summary>
/// Names the decision blocked by an unresolved question.
/// </summary>
public sealed record ScenarioOpenQuestion(string Question, string Blocks);
