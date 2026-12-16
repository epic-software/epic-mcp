namespace Epic.Designer.Addresses;

/// <summary>
/// Names a process flow, as its address <c>…/domains/{domainId}/flows/{flowId}</c> does.
/// </summary>
/// <param name="WorkspaceId">ID of the workspace that owns the domain.</param>
/// <param name="DomainId">ID of the domain that owns the flow.</param>
/// <param name="FlowId">ID of the flow.</param>
public sealed record DesignerFlowTarget(Guid WorkspaceId, string DomainId, Guid FlowId);
