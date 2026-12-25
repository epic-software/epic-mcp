namespace Epic.Infra.Hosted.Addressing;

/// <summary>
/// What connects local Epic to a host. No value is a secret.
/// </summary>
/// <param name="Address">The address of the host, as the person configured it.</param>
/// <param name="ClientId">The client ID that the operator of the host issued for local Epic.</param>
/// <param name="SignInCommand">
/// The command line that signs the person in to this host, as the program that runs local Epic offers it. A person is
/// shown it when a sign-in is required.
/// </param>
/// <param name="SignInShell">
/// The shell that <paramref name="SignInCommand"/> is written for, such as PowerShell, or <see langword="null"/> when it
/// runs as typed in any terminal.
/// </param>
public sealed record HostSettings(HostAddress Address, string ClientId, string SignInCommand, string? SignInShell = null)
{
    /// <summary>When set, require this Epic issuer and bind both requests to the resource named by the host.</summary>
    public string? IdentityIssuer { get; init; }

    /// <summary>
    /// Whether the person lets this PC send the text of source files to this host. It is false unless the configuration of
    /// the PC says so, and no call of a tool changes it.
    /// </summary>
    public bool SourceTextAllowed { get; init; }

    /// <summary>
    /// What a person does to allow source text, as the program that runs local Epic offers it, or <see langword="null"/>
    /// when that program has no such setting.
    /// </summary>
    public string? SourceTextInstruction { get; init; }
}
