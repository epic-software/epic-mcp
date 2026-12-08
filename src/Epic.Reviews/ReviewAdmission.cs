using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Epic.Reviews.Contracts;
using Epic.Reviews.Domain;

namespace Epic.Reviews;

/// <summary>
/// Turns a rule that caller input breaks into the validation failure that transports report.
/// </summary>
/// <remarks>
/// Domain constructors and request mappers signal a broken rule with <see cref="ReviewRuleException"/>. Runtime
/// argument exceptions stay programming errors and reach the host's internal error boundary.
/// </remarks>
internal static class ReviewAdmission
{
    /// <summary>
    /// Builds a domain value from caller input.
    /// </summary>
    /// <typeparam name="T">The admitted value.</typeparam>
    /// <param name="build">Constructs the value; it must do nothing but construct domain values.</param>
    /// <returns>The admitted value.</returns>
    /// <exception cref="ReviewValidationException">The input breaks a domain rule; the message names the rule.</exception>
    internal static T Admit<T>(Func<T> build)
    {
        try
        {
            return build();
        }
        catch (ReviewRuleException error)
        {
            throw new ReviewValidationException(error.Message, error);
        }
    }

    /// <summary>
    /// Rejects an absent required value of caller input as a broken rule.
    /// </summary>
    /// <param name="value">The value the caller must supply.</param>
    /// <param name="member">The input member, taken from the argument expression when omitted.</param>
    /// <exception cref="ReviewRuleException">The value is null.</exception>
    internal static void Require([NotNull] object? value, [CallerArgumentExpression(nameof(value))] string? member = null)
    {
        if (value is null)
        {
            throw new ReviewRuleException("Supply a value.", member);
        }
    }
}
