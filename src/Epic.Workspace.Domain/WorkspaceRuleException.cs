namespace Epic.Workspace.Domain;

/// <summary>
/// Reports a value that breaks a rule of the Workspace model.
/// </summary>
/// <remarks>
/// Raised by the aggregates and value objects for a name, an address or an identity they do not admit. The
/// message states the rule in words the supplier of the value can act on. A missing object reference stays
/// an <see cref="ArgumentNullException"/> and a conflict with retained state stays an
/// <see cref="InvalidOperationException"/>, so a caller that presents this exception never presents a
/// programming error by accident.
/// </remarks>
/// <param name="message">The broken rule, readable by whoever supplied the value.</param>
/// <param name="member">The input member that broke the rule, or null when no single member did.</param>
/// <param name="innerException">The failure that revealed the broken rule, when there is one.</param>
public sealed class WorkspaceRuleException(string message, string? member = null, Exception? innerException = null)
    : Exception(message, innerException)
{
    /// <summary>
    /// Names the input member that broke the rule, when one member did.
    /// </summary>
    public string? Member { get; } = member;
}
