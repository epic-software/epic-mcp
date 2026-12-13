using System.Collections.ObjectModel;
using Epic.Requests;

namespace Epic.Mcp;

/// <summary>
/// What a permission check decides on for a typed request: the action, what it acts on and how the request came in.
/// </summary>
/// <remarks>
/// <para>
/// A rule that depends on more than the name of an action, such as one of an organization, reads it here. The
/// port takes this one value, so a rule that needs more gets a new member here, and no method of the port and no
/// implementation of it changes.
/// </para>
/// <para>
/// Not built: a handler that loaded its target may demand again with what it loaded, as members of
/// <see cref="Attributes"/>. A caller who may not read a target is then answered that the action is not allowed,
/// never that the target was not found, so that a refusal does not tell whether the target exists.
/// </para>
/// </remarks>
/// <param name="Action">Ordinal, case-sensitive action identifier.</param>
/// <param name="Target">
/// The address the action acts on, as the request type writes the target it read, not as the caller spelled it.
/// </param>
/// <param name="RequestType">Name of the request type, as it is registered.</param>
/// <param name="Version">Version of the contract that the request named.</param>
/// <param name="Installation">The kind of installation that the request reached.</param>
/// <param name="Door">The door the request came through.</param>
public sealed record CapabilityCheck(string Action, string Target, string RequestType, int Version, InstallationKind Installation,
    RequestDoor Door)
{
    /// <summary>
    /// Gets what else a rule may read, by name. The set is open: the library fills none of it and reads none of it.
    /// </summary>
    public IReadOnlyDictionary<string, string> Attributes { get; init; } = ReadOnlyDictionary<string, string>.Empty;
}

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
    /// Refuses an action whose budget is spent, without consuming a permit of it.
    /// </summary>
    /// <param name="action">Ordinal, case-sensitive action identifier.</param>
    /// <remarks>
    /// A caller that does something outside this process before it calls <see cref="Demand(string)"/>, such as a
    /// question to a host, asks this first. A caller who has to wait then sends nothing. It decides no permission and
    /// promises no permit: another call may take the last one in the meantime, so the caller still demands the action.
    /// The default lets every action through, which is right for an authorization without a budget. A budget decorator
    /// raises the same exception as <see cref="Demand(string)"/>, which implements <see cref="IBudgetRefusal"/>, and
    /// asks the authorization that it wraps as well.
    /// </remarks>
    void RequireBudget(string action) { }

    /// <summary>
    /// Checks permission for an action of a typed request on its target, without consuming an operation permit.
    /// </summary>
    /// <param name="check">The action, the target and how the request came in.</param>
    /// <returns>True when the configured caller may invoke this action on this target.</returns>
    /// <remarks>The default decides by the name of the action alone.</remarks>
    bool Allows(CapabilityCheck check)
    {
        ArgumentNullException.ThrowIfNull(check);
        return Allows(check.Action);
    }

    /// <summary>
    /// Enforces permission for an action of a typed request on its target and, for a budget decorator, consumes
    /// one permit of the rate limit.
    /// </summary>
    /// <param name="check">The action, the target and how the request came in.</param>
    /// <exception cref="CapabilityDeniedException">Caller permission is absent.</exception>
    /// <remarks>
    /// The default calls <see cref="Demand(string)"/>, which for a budget decorator that does not know typed
    /// requests also draws the budget of the effect. A decorator that knows them draws that budget in
    /// <see cref="Charge"/> and not here.
    /// </remarks>
    void Demand(CapabilityCheck check)
    {
        ArgumentNullException.ThrowIfNull(check);
        Demand(check.Action);
    }

    /// <summary>
    /// Draws the budget of the effect of a typed request that is new. A store operation calls it inside its write,
    /// through <see cref="RequestBudget"/>.
    /// </summary>
    /// <param name="check">The action, the target and how the request came in.</param>
    /// <remarks>
    /// The default draws nothing. A budget decorator whose budget is spent raises an exception that implements
    /// <see cref="IBudgetRefusal"/>.
    /// </remarks>
    void Charge(CapabilityCheck check) { }
}
