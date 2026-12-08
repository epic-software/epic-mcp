using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace Epic.Primitives;

/// <summary>
/// Identifies a broken caller-input rule independently of runtime argument errors.
/// </summary>
public sealed class InputRuleException(string message, string? parameterName = null, Exception? innerException = null)
    : ArgumentException(message, parameterName, innerException)
{
    /// <summary>
    /// Rejects a missing required value as an input rule failure.
    /// </summary>
    public static void RequireValue([NotNull] object? value, [CallerArgumentExpression(nameof(value))] string? parameterName = null)
    {
        if (value is null)
        {
            throw new InputRuleException("Supply a value.", parameterName);
        }
    }

    /// <summary>
    /// Rejects missing or whitespace-only text as an input rule failure.
    /// </summary>
    public static void RequireText([NotNull] string? value, [CallerArgumentExpression(nameof(value))] string? parameterName = null)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new InputRuleException("Supply nonblank text.", parameterName);
        }
    }
}
