namespace Epic.Designer.Requests;

/// <summary>
/// The fields of a request that selects the root flow of a scenario. The version that was read is its precondition.
/// </summary>
/// <param name="ProcessFlowId">ID of a root flow of the same domain (a UUID), or <see langword="null"/> to clear the flow of the scenario.</param>
public sealed record SetScenarioFlowInput(string? ProcessFlowId = null);
