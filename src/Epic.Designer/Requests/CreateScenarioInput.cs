using Epic.Designer.Contracts;

namespace Epic.Designer.Requests;

/// <summary>
/// The fields of a request that creates one catalogue scenario with its flows, steps and requirement links, or
/// previews it.
/// </summary>
/// <param name="Id">The new stable ID of the scenario.</param>
/// <param name="Title">Title of the scenario.</param>
/// <param name="Narrative">The authored content of the scenario.</param>
/// <param name="RootFlow">The new root flow and its subprocesses, or <see langword="null"/> for none.</param>
/// <param name="RequirementLinks">Links from existing requirements to new steps, or <see langword="null"/> for none.</param>
/// <param name="DryRun">
/// True to check the scenario and answer what would be created, without storing anything; <see langword="null"/> to
/// create it. False is refused, so that a creation has one spelling.
/// </param>
public sealed record CreateScenarioInput(string Id, string Title, ScenarioNarrative Narrative, CreateScenarioRootFlow? RootFlow = null,
    ScenarioRequirementBinding[]? RequirementLinks = null, bool? DryRun = null);
