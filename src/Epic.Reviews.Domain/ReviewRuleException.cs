namespace Epic.Reviews.Domain;

/// <summary>
/// Signals that supplied input or a requested change breaks a Reviews rule.
/// </summary>
/// <remarks>
/// Raised only for rules a caller can correct. Programming errors keep the runtime argument exceptions, so the
/// application translates this type without also catching those.
/// </remarks>
/// <param name="message">The rule in words a caller can act on.</param>
/// <param name="member">The input member that broke the rule, when one member did.</param>
/// <param name="innerException">The failure that revealed the broken rule, retained for diagnostics.</param>
public sealed class ReviewRuleException(string message, string? member = null, Exception? innerException = null)
    : Exception(message, innerException)
{
    /// <summary>
    /// Names the input member that broke the rule, or null when the rule spans several members.
    /// </summary>
    public string? Member { get; } = member;
}
