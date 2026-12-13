namespace Epic.Infra.Hosted.SignIn;

/// <summary>
/// Reports why a sign-in did not complete. The message is written for the person who ran the sign-in and holds nothing
/// of a token, a code, a verifier or a state.
/// </summary>
/// <remarks>
/// A host or an authorization server can repeat such a value in any text of its answer, so whoever creates the report
/// puts no text of an answer in it. What it can say of an answer is its status, the host name and port of an address, and
/// an error code that the standards define (<see cref="Flow.RefusalWords"/>).
/// </remarks>
public sealed class HostSignInException : Exception
{
    /// <summary>
    /// Creates the report.
    /// </summary>
    public HostSignInException() : base("The sign-in did not complete.") { }

    /// <summary>
    /// Creates the report with its reason.
    /// </summary>
    /// <param name="message">The reason, for the person.</param>
    public HostSignInException(string message) : base(message) { }

    /// <summary>
    /// Creates the report with its reason and the failure behind it.
    /// </summary>
    /// <param name="message">The reason, for the person.</param>
    /// <param name="innerException">The failure behind it.</param>
    public HostSignInException(string message, Exception innerException) : base(message, innerException) { }
}
