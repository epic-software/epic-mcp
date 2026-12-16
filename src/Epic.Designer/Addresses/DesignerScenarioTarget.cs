namespace Epic.Designer.Addresses;

/// <summary>
/// Names a scenario, as its address <c>…/domains/{domainId}/scenarios/{scenarioId}</c> does.
/// </summary>
/// <param name="WorkspaceId">ID of the workspace that owns the domain.</param>
/// <param name="DomainId">ID of the domain that owns the scenario.</param>
/// <param name="ScenarioId">The stable ID of the scenario.</param>
public sealed record DesignerScenarioTarget(Guid WorkspaceId, string DomainId, string ScenarioId);
