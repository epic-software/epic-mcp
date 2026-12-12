namespace Epic.Infra.Hosted.SignIn;

/// <summary>
/// Reports that local Epic has no sign-in that the host accepts. Nothing was carried out for the request.
/// </summary>
public sealed class HostSignInRequiredException : Exception
{
    /// <summary>
    /// What a person is told. It names what to do and holds nothing of a token.
    /// </summary>
    public const string Instruction = "Sign-in required. Local Epic is connected to a host and has no sign-in that the host accepts.";

    /// <summary>
    /// Creates the report.
    /// </summary>
    public HostSignInRequiredException() : base(Instruction) { }

    /// <summary>
    /// Creates the report with another text.
    /// </summary>
    /// <param name="message">The text.</param>
    public HostSignInRequiredException(string message) : base(message) { }

    /// <summary>
    /// Creates the report with another text and the failure behind it.
    /// </summary>
    /// <param name="message">The text.</param>
    /// <param name="innerException">The failure behind it.</param>
    public HostSignInRequiredException(string message, Exception innerException) : base(message, innerException) { }
}
