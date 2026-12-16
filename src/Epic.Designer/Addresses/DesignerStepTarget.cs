namespace Epic.Designer.Addresses;

/// <summary>
/// Names a step of a process flow, as its address <c>…/domains/{domainId}/flows/{flowId}/steps/{stepId}</c> does.
/// </summary>
/// <param name="WorkspaceId">ID of the workspace that owns the domain.</param>
/// <param name="DomainId">ID of the domain that owns the flow.</param>
/// <param name="FlowId">ID of the flow that owns the step.</param>
/// <param name="StepId">ID of the step.</param>
public sealed record DesignerStepTarget(Guid WorkspaceId, string DomainId, Guid FlowId, Guid StepId);
