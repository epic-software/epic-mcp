using Epic.Requests;

namespace Epic.Mcp;

/// <summary>
/// What a permission check knows about a typed request beside the action and the target.
/// </summary>
/// <remarks>
/// A rule that depends on more than the name of an action, such as one of an organization, reads it here. The
/// record can gain members without a change to the port.
/// </remarks>
/// <param name="RequestType">Name of the request type, as it is registered.</param>
/// <param name="Installation">The kind of installation that the request reached.</param>
/// <param name="Door">The door the request came through.</param>
public sealed record CapabilityContext(string RequestType, InstallationKind Installation, RequestDoor Door);

/// <summary>
/// Separates selected capability existence from caller permission and operation-budget enforcement.
/// </summary>
public interface ICapabilityAuthorization
{
    /// <summary>
    /// Checks permission without consuming an operation permit.
    /// </summary>
    /// <param name="action">Ordinal, case-sensitive action identifier.</param>
    /// <returns>True when the configured caller may invoke this action.</returns>
    bool Allows(string action);
    /// <summary>
    /// Enforces permission and, for a budget decorator, consumes one operation permit.
    /// </summary>
    /// <param name="action">Ordinal, case-sensitive action identifier.</param>
    /// <exception cref="CapabilityDeniedException">Caller permission is absent.</exception>
    /// <remarks>
    /// A budget decorator whose budget is exhausted raises an exception that implements <see cref="IBudgetRefusal"/>.
    /// </remarks>
    void Demand(string action);

    /// <summary>
    /// Checks permission for an action on one target, without consuming an operation permit.
    /// </summary>
    /// <param name="action">Ordinal, case-sensitive action identifier.</param>
    /// <param name="target">The address the action would act on.</param>
    /// <param name="context">The request type, the kind of installation and the door.</param>
    /// <returns>True when the configured caller may invoke this action on this target.</returns>
    /// <remarks>The default decides by the name of the action alone.</remarks>
    bool Allows(string action, string target, CapabilityContext context) => Allows(action);

    /// <summary>
    /// Enforces permission for an action of a typed request on one target and, for a budget decorator, consumes
    /// one permit of the rate limit.
    /// </summary>
    /// <param name="action">Ordinal, case-sensitive action identifier.</param>
    /// <param name="target">The address the action acts on.</param>
    /// <param name="context">The request type, the kind of installation and the door.</param>
    /// <exception cref="CapabilityDeniedException">Caller permission is absent.</exception>
    /// <remarks>
    /// The default calls <see cref="Demand(string)"/>, which for a budget decorator that does not know typed
    /// requests also draws the budget of the effect. A decorator that knows them draws that budget in
    /// <see cref="Charge"/> and not here.
    /// </remarks>
    void Demand(string action, string target, CapabilityContext context) => Demand(action);

    /// <summary>
    /// Draws the budget of the effect of a typed request that is new. A store operation calls it inside its write,
    /// through <see cref="RequestBudget"/>.
    /// </summary>
    /// <param name="action">Ordinal, case-sensitive action identifier.</param>
    /// <param name="target">The address the action acts on.</param>
    /// <param name="context">The request type, the kind of installation and the door.</param>
    /// <remarks>
    /// The default draws nothing. A budget decorator whose budget is spent raises an exception that implements
    /// <see cref="IBudgetRefusal"/>.
    /// </remarks>
    void Charge(string action, string target, CapabilityContext context) { }
}
