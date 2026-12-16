using Epic.Designer.Contracts;

namespace Epic.Designer.Requests;

/// <summary>
/// The fields of a request that saves the title and narrative of a scenario. The version that an edit read is its
/// precondition.
/// </summary>
/// <param name="Title">Title of the scenario.</param>
/// <param name="Narrative">The authored content of the scenario.</param>
/// <param name="NewProcessFlowId">
/// A new, unused flow ID (a UUID) to create an empty root flow for a scenario that has none, or
/// <see langword="null"/> to leave the flow as it is.
/// </param>
public sealed record SaveScenarioInput(string Title, ScenarioNarrative Narrative, string? NewProcessFlowId = null);
