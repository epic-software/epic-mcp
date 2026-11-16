namespace Epic.Reviews.Contracts;

/// <summary>
/// Reports that the addressed review record does not exist in the selected scope.
/// </summary>
/// <remarks>A record in another workspace and a record that does not exist are reported the same way.</remarks>
public class ReviewNotFoundException : Exception
{
    /// <summary>
    /// Reports a missing record without naming it.
    /// </summary>
    public ReviewNotFoundException()
        : base("The review record does not exist in the selected scope.")
    {
    }

    /// <summary>
    /// Reports a missing record with a caller-readable explanation.
    /// </summary>
    /// <param name="message">The explanation shown to the caller.</param>
    public ReviewNotFoundException(string message)
        : base(message)
    {
    }

    /// <summary>
    /// Reports a missing record and keeps the failure that detected it.
    /// </summary>
    /// <param name="message">The explanation shown to the caller.</param>
    /// <param name="innerException">The failure retained for diagnostics, or null.</param>
    public ReviewNotFoundException(string message, Exception? innerException)
        : base(message, innerException)
    {
    }
}
