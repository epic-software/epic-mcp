namespace Epic.Modules.Workspace;

/// <summary>
/// Reports whether a pending link was released.
/// </summary>
/// <param name="Abandoned">True when Epic released the pending assignment without touching checkout files.</param>
public sealed record RepositoryLinkAbandonment(bool Abandoned);
