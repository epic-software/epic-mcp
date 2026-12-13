namespace Epic.Mcp;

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
}
