namespace Epic.Modules.Reviews;

/// <summary>
/// Names the person on whose behalf this host decides Flags.
/// </summary>
/// <remarks>
/// The name is recorded as decision attribution. It is supplied by the host and is not authenticated by Reviews.
/// </remarks>
public interface IDecisionActor
{
    /// <summary>
    /// The nonblank name recorded with a decision.
    /// </summary>
    /// <value>The attribution of the deciding actor.</value>
    string Name { get; }
}

/// <summary>
/// Attributes decisions to the operating system account that runs the host.
/// </summary>
/// <remarks>
/// This suits a host that one person starts for themselves. A host that runs under a service account must
/// register another <see cref="IDecisionActor"/>.
/// </remarks>
internal sealed class HostAccountDecisionActor : IDecisionActor
{
    /// <inheritdoc />
    public string Name => Environment.UserName;
}
