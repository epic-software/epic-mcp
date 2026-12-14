using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace Epic.Index.Domain;

/// <summary>
/// Signals that caller input or a requested change breaks an Index rule.
/// </summary>
/// <remarks>
/// Raised by the aggregates, the application layer and the storage adapters for input the caller can correct.
/// It is never raised for programming errors, which stay <see cref="ArgumentNullException"/>,
/// <see cref="ArgumentOutOfRangeException"/> or <see cref="InvalidOperationException"/>, so a boundary that
/// reports it to callers never reports an internal fault by accident.
/// </remarks>
/// <param name="message">Caller-readable statement of the rule.</param>
/// <param name="member">The input member that broke the rule, or null when no single member did.</param>
/// <param name="innerException">The lower-level rejection this rule restates, when there is one.</param>
public sealed class IndexRuleException(string message, string? member = null, Exception? innerException = null)
    : Exception(message, innerException)
{
    /// <summary>
    /// Names the input member that broke the rule, when one member did.
    /// </summary>
    public string? Member { get; } = member;

    /// <summary>
    /// Rejects a missing required value and names its member in the message.
    /// </summary>
    /// <param name="value">The value that must be present.</param>
    /// <param name="member">The input member; the compiler supplies the argument expression when omitted.</param>
    /// <exception cref="IndexRuleException"><paramref name="value"/> is null.</exception>
    public static void RequireValue([NotNull] object? value, [CallerArgumentExpression(nameof(value))] string? member = null)
    {
        if (value is null)
        {
            throw new IndexRuleException($"Supply a value for '{member}'.", member);
        }
    }

    /// <summary>
    /// Rejects missing or whitespace-only text and names its member in the message.
    /// </summary>
    /// <param name="value">The text that must contain a character other than whitespace.</param>
    /// <param name="member">The input member; the compiler supplies the argument expression when omitted.</param>
    /// <exception cref="IndexRuleException"><paramref name="value"/> is null, empty or whitespace.</exception>
    public static void RequireText([NotNull] string? value, [CallerArgumentExpression(nameof(value))] string? member = null)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new IndexRuleException($"Supply nonblank text for '{member}'.", member);
        }
    }
}
