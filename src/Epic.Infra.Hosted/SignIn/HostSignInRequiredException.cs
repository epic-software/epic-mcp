using Epic.Infra.Hosted.Addressing;

namespace Epic.Infra.Hosted.SignIn;

/// <summary>
/// Reports that local Epic has no sign-in that the host accepts. Nothing was carried out for the request.
/// </summary>
public sealed class HostSignInRequiredException : Exception
{
    /// <summary>
    /// How every report starts. A caller can rely on it to recognise the report in a message.
    /// </summary>
    public const string Opening = "Sign-in required.";

    /// <summary>
    /// Creates the report without the command that signs in.
    /// </summary>
    public HostSignInRequiredException() : base($"{Opening} Local Epic is connected to a host and has no sign-in that the host accepts.") { }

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

    /// <summary>
    /// Creates the report for a host. It names the host, the command to run and, when only one shell runs it as printed,
    /// that shell. It holds nothing of a token.
    /// </summary>
    /// <param name="settings">What connects local Epic to the host.</param>
    /// <returns>The report.</returns>
    public static HostSignInRequiredException For(HostSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return new($"{Opening} Local Epic is connected to {settings.Address} and has no sign-in that the host accepts. "
            + $"Run this command in {settings.SignInShell ?? "a terminal"} on this PC, then try again: {settings.SignInCommand}");
    }
}
