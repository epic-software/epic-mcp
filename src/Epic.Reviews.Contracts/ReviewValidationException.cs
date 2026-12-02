namespace Epic.Reviews.Contracts;

/// <summary>
/// Reports caller input that Reviews cannot admit.
/// </summary>
/// <remarks>
/// The message is written for the caller and carries no internal detail. Programming errors keep using
/// <see cref="ArgumentException"/>, which transports do not show to callers.
/// </remarks>
public sealed class ReviewValidationException : Exception
{
    /// <summary>
    /// Reports invalid input without naming the cause.
    /// </summary>
    public ReviewValidationException()
        : base("The review request is invalid.")
    {
    }

    /// <summary>
    /// Reports invalid input with a caller-readable explanation.
    /// </summary>
    /// <param name="message">The explanation shown to the caller.</param>
    public ReviewValidationException(string message)
        : base(message)
    {
    }

    /// <summary>
    /// Reports invalid input and keeps the rule violation that detected it.
    /// </summary>
    /// <param name="message">The explanation shown to the caller.</param>
    /// <param name="innerException">The failure retained for diagnostics, or null.</param>
    public ReviewValidationException(string message, Exception? innerException)
        : base(message, innerException)
    {
    }
}
