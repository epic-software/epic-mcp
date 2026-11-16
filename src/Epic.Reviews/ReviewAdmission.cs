using Epic.Reviews.Contracts;

namespace Epic.Reviews;

/// <summary>
/// Turns a rule that caller input breaks into the validation failure that transports report.
/// </summary>
/// <remarks>
/// Domain constructors signal a broken rule with <see cref="ArgumentException"/>. Only the places that build
/// domain values from caller input go through this class, so an <see cref="ArgumentException"/> from anywhere
/// else stays a programming error.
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
        catch (ArgumentException error)
        {
            throw new ReviewValidationException(Describe(error), error);
        }
    }

    /// <summary>
    /// Gives the rule a domain rejection states, without the parameter name that .NET appends to the message.
    /// </summary>
    /// <param name="error">The domain rejection.</param>
    /// <returns>The rule in words a caller can act on. The parameter name stays on the inner exception.</returns>
    internal static string Describe(Exception error)
    {
        string message = error.Message;
        if (error is not ArgumentException { ParamName: { } parameter })
        {
            return message;
        }

        string suffix = $" (Parameter '{parameter}')";
        return message.EndsWith(suffix, StringComparison.Ordinal) ? message[..^suffix.Length] : message;
    }
}
