namespace Epic.Reviews.Contracts;

/// <summary>
/// Reports a request that conflicts with retained review state.
/// </summary>
/// <remarks>
/// Examples are an operation key or revision identity that already belongs to different content, an edit
/// of a Flag that has a terminal verdict, and a write that lost to a newer version. The caller must reload
/// before trying again.
/// </remarks>
public class ReviewConflictException : Exception
{
    /// <summary>
    /// Reports a conflict without naming the retained state.
    /// </summary>
    public ReviewConflictException()
        : base("The review request conflicts with retained state.")
    {
    }

    /// <summary>
    /// Reports a conflict with a caller-readable explanation.
    /// </summary>
    /// <param name="message">The explanation shown to the caller.</param>
    public ReviewConflictException(string message)
        : base(message)
    {
    }

    /// <summary>
    /// Reports a conflict and keeps the failure that detected it.
    /// </summary>
    /// <param name="message">The explanation shown to the caller.</param>
    /// <param name="innerException">The failure retained for diagnostics, or null.</param>
    public ReviewConflictException(string message, Exception? innerException)
        : base(message, innerException)
    {
    }
}
